using MobilniKucharka.Classes.Recipe.Sources;
using MobilniKucharka.Services.Utilities;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MobilniKucharka.Services.API
{
    public sealed record FoundImage(string FileName, byte[] Bytes, string Attribution, string Origin);

    // Jen pro vývojářský export: obrázky z Wikimedie s volnou licencí
    public static partial class WikiImageService
    {
        private const int MaxImageBytes = 1_500_000;
        private static readonly HttpClient _httpClient = CreateHttpClient();

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            client.DefaultRequestHeaders.Add("User-Agent", "MobilniKucharka-App (https://github.com/OndyMikula/MobilniKucharka; devzoufaly@gmail.com)");
            return client;
        }

        public static async Task<FoundImage?> FindAsync(BakedRecipe recipe, CancellationToken cancellationToken = default)
        {
            try
            {
                var fromPage = await FindOnSourcePageAsync(recipe, cancellationToken);
                if (fromPage != null) return fromPage;

                foreach (string query in new[] { recipe.CzechName, recipe.EnglishName ?? string.Empty }.Where(q => q.Length > 0))
                {
                    var found = await FindOnCommonsAsync(recipe, query, cancellationToken);
                    if (found != null) return found;
                }

                return null;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LoggedHttp.LogUnlessHttp(AppErrorCodes.WikiParse, "WikiImage", $"{recipe.Id} failed", ex);
                return null;
            }
        }

        // 1) obrázek ze zdrojové stránky receptu
        private static async Task<FoundImage?> FindOnSourcePageAsync(BakedRecipe recipe, CancellationToken cancellationToken)
        {
            if (!Uri.TryCreate(recipe.SourceUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return null;
            if (!uri.Host.EndsWith(".wikibooks.org", StringComparison.Ordinal) && !uri.Host.EndsWith(".wikipedia.org", StringComparison.Ordinal)) return null;

            const string prefix = "/wiki/";
            if (!uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)) return null;

            string title = Uri.UnescapeDataString(uri.AbsolutePath[prefix.Length..]).Replace('_', ' ');
            string url = $"https://{uri.Host}/w/api.php?action=parse&page={Uri.EscapeDataString(title)}&prop=wikitext&format=json&formatversion=2&redirects=1";

            using var doc = await GetJsonAsync(url, cancellationToken);
            if (doc == null || !doc.RootElement.TryGetProperty("parse", out var parse) || !parse.TryGetProperty("wikitext", out var wikitext)) return null;

            foreach (string name in ImageCandidates(wikitext.GetString() ?? string.Empty))
            {
                var found = await TryImageInfoAsync(uri.Host, "File:" + name, recipe.Id, "source-page", cancellationToken);
                if (found != null) return found;
            }

            return null;
        }

        // 2) hledání na Wikimedia Commons
        private static async Task<FoundImage?> FindOnCommonsAsync(BakedRecipe recipe, string query, CancellationToken cancellationToken)
        {
            string url = $"https://commons.wikimedia.org/w/api.php?action=query&generator=search&gsrsearch={Uri.EscapeDataString(query)}&gsrnamespace=6&gsrlimit=8&prop=imageinfo&iiprop=url|extmetadata|mime&iiurlwidth=1200&format=json&formatversion=2";

            using var doc = await GetJsonAsync(url, cancellationToken);
            if (doc == null || !doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages)) return null;

            string[] stems = NameStems(recipe);

            foreach (var page in pages.EnumerateArray().OrderBy(p => p.TryGetProperty("index", out var i) ? i.GetInt32() : 99))
            {
                string title = TextNormalizationHelper.NormalizeForComparison(Str(page, "title"));
                if (!stems.Any(s => title.Contains(s))) continue;

                var found = await TryPageAsync(page, recipe.Id, "commons-search", cancellationToken);
                if (found != null) return found;
            }

            return null;
        }

        private static async Task<FoundImage?> TryImageInfoAsync(string host, string fileTitle, string recipeId, string origin, CancellationToken cancellationToken)
        {
            string url = $"https://{host}/w/api.php?action=query&titles={Uri.EscapeDataString(fileTitle)}&prop=imageinfo&iiprop=url|extmetadata|mime&iiurlwidth=1200&format=json&formatversion=2";

            using var doc = await GetJsonAsync(url, cancellationToken);
            if (doc == null || !doc.RootElement.TryGetProperty("query", out var q) || !q.TryGetProperty("pages", out var pages)) return null;

            foreach (var page in pages.EnumerateArray())
            {
                var found = await TryPageAsync(page, recipeId, origin, cancellationToken);
                if (found != null) return found;
            }

            return null;
        }

        private static async Task<FoundImage?> TryPageAsync(JsonElement page, string recipeId, string origin, CancellationToken cancellationToken)
        {
            if (!page.TryGetProperty("imageinfo", out var infos) || infos.GetArrayLength() == 0) return null;

            var info = infos[0];
            string mime = Str(info, "mime");
            if (mime is not ("image/jpeg" or "image/png")) return null;

            string imageUrl = Str(info, "thumburl");
            if (imageUrl.Length == 0) imageUrl = Str(info, "url");

            info.TryGetProperty("extmetadata", out var meta);
            string license = Meta(meta, "LicenseShortName");

            if (!FreeLicenseRegex().IsMatch(license))
            {
                AppLog.WriteWarn(AppErrorCodes.WikiParse, "WikiImage", $"{recipeId}: skipped {Str(page, "title")} (license '{license}')");
                return null;
            }

            byte[]? bytes = await DownloadAsync(imageUrl, cancellationToken);
            if (bytes == null) return null;

            string artist = HtmlToText(Meta(meta, "Artist"));
            string attribution = $"Foto: {(artist.Length > 0 ? artist + ", " : string.Empty)}{license} - {Str(info, "descriptionurl")}";
            string extension = mime == "image/png" ? ".png" : ".jpg";

            return new FoundImage($"trad_{recipeId}{extension}", bytes, attribution, origin);
        }

        private static List<string> ImageCandidates(string wikitext)
        {
            var names = new List<string>();
            foreach (Match m in ImageParamRegex().Matches(wikitext)) names.Add(m.Groups[1].Value);
            foreach (Match m in FileRefRegex().Matches(wikitext)) names.Add(m.Groups[1].Value);

            return [.. names
                .Select(n => n.Trim().Replace('_', ' '))
                .Where(n => n.Length > 0 && ImageExtensionRegex().IsMatch(n) && !JunkImageRegex().IsMatch(n))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(6)];
        }

        // Prvních 5 písmen slov z názvu (čeština se skloňuje)
        private static string[] NameStems(BakedRecipe recipe)
        {
            string text = string.Join(" ", new[] { recipe.CzechName, recipe.EnglishName ?? string.Empty }.Concat(recipe.Aliases));

            return [.. TextNormalizationHelper.NormalizeForComparison(text)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length >= 5)
                .Select(w => w[..5])
                .Distinct()];
        }

        // Wikimedia omezuje rychlost dotazů (HTTP 429)
        private static Task ThrottleAsync(CancellationToken cancellationToken) => Task.Delay(400, cancellationToken);

        private static async Task<JsonDocument?> GetJsonAsync(string url, CancellationToken cancellationToken)
        {
            await ThrottleAsync(cancellationToken);

            using var response = await LoggedHttp.GetAsync(_httpClient, "WikiImage", url, AppErrorCodes.WikiHttp, cancellationToken: cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            string? json = await LoggedHttp.ReadJsonAsync(response, "WikiImage", cancellationToken);
            return json == null ? null : JsonDocument.Parse(json);
        }

        private static async Task<byte[]?> DownloadAsync(string url, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(url)) return null;

            await ThrottleAsync(cancellationToken);

            using var response = await LoggedHttp.GetAsync(_httpClient, "WikiImage", url, AppErrorCodes.WikiHttp, cancellationToken: cancellationToken);
            if (!response.IsSuccessStatusCode) return null;

            byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
            return bytes.Length is > 0 and <= MaxImageBytes ? bytes : null;
        }

        private static string Str(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
                ? v.GetString() ?? string.Empty
                : string.Empty;

        private static string Meta(JsonElement meta, string name) =>
            meta.ValueKind == JsonValueKind.Object && meta.TryGetProperty(name, out var m) ? Str(m, "value") : string.Empty;

        private static string HtmlToText(string html)
        {
            string text = WebUtility.HtmlDecode(HtmlTagRegex().Replace(html, string.Empty));
            text = WhitespaceRegex().Replace(text, " ").Trim();
            return text.Length > 80 ? text[..80] + "..." : text;
        }

        [GeneratedRegex(@"\|\s*(?:obrázek|obrazek|image)\s*=\s*([^\n|}]+)", RegexOptions.IgnoreCase)]
        private static partial Regex ImageParamRegex();

        [GeneratedRegex(@"(?:Soubor|File|Obrázek|Image)\s*:\s*([^|\]\n<]+)", RegexOptions.IgnoreCase)]
        private static partial Regex FileRefRegex();

        [GeneratedRegex(@"\.(?:jpe?g|png)\s*$", RegexOptions.IgnoreCase)]
        private static partial Regex ImageExtensionRegex();

        [GeneratedRegex(@"flag|logo|icon|ikona|commons-|wikibooks|wikipedia|\bmap|symbol|stub|portal|question|ambox|edit-", RegexOptions.IgnoreCase)]
        private static partial Regex JunkImageRegex();

        // Jen CC BY, CC BY-SA, CC0 a volné dílo; NC/ND a GFDL ne
        [GeneratedRegex(@"^(?:CC[ -]BY(?:-SA)?(?![-\w])|CC0|Public domain|PD[- ])", RegexOptions.IgnoreCase)]
        private static partial Regex FreeLicenseRegex();

        [GeneratedRegex(@"<[^>]+>")]
        private static partial Regex HtmlTagRegex();

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespaceRegex();
    }
}
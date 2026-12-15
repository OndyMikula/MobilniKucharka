using MobilniKucharka.Classes.Recipe.Sources;
using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MobilniKucharka.Services.API
{
    // Recepty z Wikimedia (CC BY-SA), stahuje se jen wikitext jedné stránky
    public static partial class WikiRecipeService
    {
        private static readonly HttpClient _httpClient = CreateHttpClient();

        private sealed record Section(int Level, string Heading, List<string> Lines);

        private static HttpClient CreateHttpClient()
        {
            var client = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            client.DefaultRequestHeaders.Add("User-Agent", "MobilniKucharka-App (https://github.com/OndyMikula/MobilniKucharka; devzoufaly@gmail.com)");
            return client;
        }

        public static async Task<BakedRecipe?> FetchBakedAsync(TraditionalRecipeEntry entry, CancellationToken cancellationToken = default)
        {
            string url = $"https://{entry.Host}/w/api.php?action=parse&page={Uri.EscapeDataString(entry.PageTitle)}&prop=wikitext&format=json&formatversion=2&redirects=1";

            try
            {
                using var response = await LoggedHttp.GetAsync(_httpClient, "Wiki", url, AppErrorCodes.WikiHttp, cancellationToken: cancellationToken);
                if (!response.IsSuccessStatusCode) return null;

                string? json = await LoggedHttp.ReadJsonAsync(response, "Wiki", cancellationToken);
                if (json == null) return null;

                using var doc = JsonDocument.Parse(json);
                if (!doc.RootElement.TryGetProperty("parse", out var parse) || !parse.TryGetProperty("wikitext", out var wikitext))
                {
                    AppLog.WriteWarn(AppErrorCodes.WikiParse, "Wiki", $"{entry.Id}: page not found");
                    return null;
                }

                return BuildBaked(entry, wikitext.GetString() ?? string.Empty);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LoggedHttp.LogUnlessHttp(AppErrorCodes.WikiParse, "Wiki", $"{entry.Id} failed", ex);
                return null;
            }
        }

        private static BakedRecipe? BuildBaked(TraditionalRecipeEntry entry, string wikitext)
        {
            var sections = ParseSections(wikitext);
            var scope = ScopeFor(sections, entry.Section);

            var ingredientSection = scope.FirstOrDefault(s => IngredientHeadingRegex().IsMatch(s.Heading));
            var stepSection = scope.FirstOrDefault(s => StepHeadingRegex().IsMatch(s.Heading));

            var rawLines = (ingredientSection?.Lines ?? [])
                .Where(l => l.StartsWith('*'))
                .Select(CleanLine)
                .Where(l => l.Length > 0)
                .Select(ToRawLine)
                .ToList();

            var steps = ExtractSteps(stepSection);

            if (rawLines.Count == 0) rawLines = ExtractInfoboxIngredients(wikitext);
            bool stepsFromBody = steps.Count == 0;
            if (stepsFromBody) steps = ExtractBodyParagraphs(sections[0]);

            if (rawLines.Count == 0 || steps.Count == 0)
            {
                string headings = string.Join(" | ", sections.Skip(1).Select(s => s.Heading).Take(10));
                string start = wikitext[..Math.Min(100, wikitext.Length)];
                AppLog.WriteWarn(AppErrorCodes.WikiParse, "Wiki", $"{entry.Id}: {rawLines.Count}/{steps.Count}; len {wikitext.Length}; headings: {headings}; start: {start}"); return null;
            }

            return new BakedRecipe
            {
                Id = entry.Id,
                CzechName = entry.CzechName,
                EnglishName = entry.EnglishName,
                Aliases = [.. entry.Aliases ?? []],
                Language = entry.Language,
                Description = stepsFromBody ? string.Empty : ExtractDescription(sections[0]),
                IngredientsRaw = string.Join("\n", rawLines),
                Steps = steps,
                SourceUrl = entry.PageUrl,
                Attribution = $"{entry.SourceName} contributors, CC BY-SA - {entry.PageUrl}"
            };
        }

        private static List<Section> ParseSections(string wikitext)
        {
            var sections = new List<Section> { new(0, string.Empty, []) };

            foreach (string raw in wikitext.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                var heading = HeadingRegex().Match(line);

                if (heading.Success)
                    sections.Add(new Section(heading.Groups[1].Length, CleanWikiText(heading.Groups[2].Value), []));
                else
                    sections[^1].Lines.Add(line);
            }

            return sections;
        }

        // Jen sekce se zadaným nadpisem a její podsekce
        private static List<Section> ScopeFor(List<Section> sections, string? sectionName)
        {
            if (string.IsNullOrEmpty(sectionName)) return sections;

            int start = sections.FindIndex(s => s.Heading.Contains(sectionName, StringComparison.OrdinalIgnoreCase));
            if (start < 0) return sections;

            var scope = new List<Section> { sections[start] };
            for (int i = start + 1; i < sections.Count && sections[i].Level > sections[start].Level; i++)
                scope.Add(sections[i]);

            return scope;
        }

        private static List<string> ExtractSteps(Section? section)
        {
            if (section == null) return [];

            var lines = section.Lines.Where(l => !ImageLineRegex().IsMatch(l)).ToList();
            var listed = lines.Where(l => l.StartsWith('#') || l.StartsWith('*')).ToList();
            var source = listed.Count > 0
                ? listed
                : [.. lines.Where(l => !string.IsNullOrWhiteSpace(l))];

            return [.. source.Select(CleanLine).Where(l => l.Length > 0)];
        }

        private static string ExtractDescription(Section intro)
        {
            string? paragraph = intro.Lines
                .Where(l => l.Length > 0 && l[0] is not ('*' or '#' or ':' or '|' or '!' or '{'))
                .Select(CleanLine)
                .FirstOrDefault(l => l.Length > 40);

            if (paragraph == null) return string.Empty;
            return paragraph.Length > 500 ? paragraph[..500] + "..." : paragraph;
        }

        // Suroviny z parametru "| ingredience =" šablony Infobox - recept
        private static List<string> ExtractInfoboxIngredients(string wikitext)
        {
            var result = new List<string>();
            bool inside = false;

            foreach (string raw in wikitext.Split('\n'))
            {
                string line = raw.TrimEnd('\r');

                if (!inside)
                {
                    var start = IngredientParamRegex().Match(line);
                    if (!start.Success) continue;

                    inside = true;
                    line = start.Groups[1].Value;
                }
                else if (line.TrimStart().StartsWith('|') || line.TrimStart().StartsWith("}}"))
                {
                    break;
                }

                if (line.TrimStart().StartsWith('*'))
                {
                    string cleaned = CleanLine(line);
                    if (cleaned.Length > 0) result.Add(ToRawLine(cleaned));
                }
            }

            return result;
        }

        // Odstavce mimo šablony (postup bez nadpisu)
        private static List<string> ExtractBodyParagraphs(Section intro)
        {
            var result = new List<string>();
            int depth = 0;

            foreach (string line in intro.Lines)
            {
                int before = depth;
                depth += CountOf(line, "{{") - CountOf(line, "}}");
                if (before > 0 || depth > 0 || line.Contains("{{")) continue;

                string cleaned = CleanLine(line);
                if (cleaned.Length > 0) result.Add(cleaned);
            }

            return result;
        }

        private static int CountOf(string text, string token) =>
            (text.Length - text.Replace(token, string.Empty).Length) / token.Length;

        [GeneratedRegex(@"^\s*\|\s*ingredience\s*=(.*)$", RegexOptions.IgnoreCase)]
        private static partial Regex IngredientParamRegex();

        [GeneratedRegex(@"\.(?:jpe?g|png|gif|svg|webp)\b|^\s*</?gallery", RegexOptions.IgnoreCase)]
        private static partial Regex ImageLineRegex();

        // "Název|Množství", dkg se převede na g (parser dkg nezná)
        private static string ToRawLine(string text)
        {
            text = RangeRegex().Replace(text, "$1");

            if (!NutritionEstimationService.TryReadLeadingQuantity(text, out double quantity, out int length))
                return text;

            string amount = text[..length].Trim();
            string rest = text[length..].TrimStart();

            var unit = UnitRegex().Match(rest);
            if (!unit.Success) return $"{StripOf(rest)}|{amount} ks";

            string unitText = unit.Value.TrimEnd('.');
            string name = StripOf(rest[unit.Length..].Trim().TrimStart('-', '–', '—', ' '));

            if (unitText.Equals("dkg", StringComparison.OrdinalIgnoreCase))
            {
                amount = (quantity * 10).ToString("0.##", CultureInfo.InvariantCulture);
                unitText = "g";
            }

            return $"{name}|{amount} {unitText}";
        }

        private static string StripOf(string name) =>
            name.StartsWith("of ", StringComparison.OrdinalIgnoreCase) ? name[3..].TrimStart() : name;

        private static string CleanLine(string line) =>
            CleanWikiText(line.TrimStart('*', '#', ':', ' ')).Trim();

        private static string CleanWikiText(string text)
        {
            string result = RefRegex().Replace(text, string.Empty);
            result = CommentRegex().Replace(result, string.Empty);

            for (int i = 0; i < 5; i++)
                result = TemplateRegex().Replace(result, string.Empty);

            result = FileLinkRegex().Replace(result, string.Empty);
            result = WikiLinkRegex().Replace(result, m => m.Groups[2].Success ? m.Groups[2].Value : m.Groups[1].Value);
            result = ExternalLinkRegex().Replace(result, "$1");
            result = HtmlTagRegex().Replace(result, string.Empty);
            result = result.Replace("'''", string.Empty).Replace("''", string.Empty).Replace("[[", string.Empty).Replace("]]", string.Empty);

            return WhitespaceRegex().Replace(WebUtility.HtmlDecode(result), " ").Trim();
        }

        [GeneratedRegex(@"^(={1,6})\s*(.+?)\s*\1\s*$")]
        private static partial Regex HeadingRegex();

        [GeneratedRegex(@"<ref[^>]*?/>|<ref[^>]*>.*?</ref>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
        private static partial Regex RefRegex();

        [GeneratedRegex(@"<!--.*?-->", RegexOptions.Singleline)]
        private static partial Regex CommentRegex();

        [GeneratedRegex(@"\{\{[^{}]*\}\}")]
        private static partial Regex TemplateRegex();

        [GeneratedRegex(@"\[\[(?:Soubor|File|Kategorie|Category|Obrázek|Image):.*?\]\]", RegexOptions.IgnoreCase)]
        private static partial Regex FileLinkRegex();

        [GeneratedRegex(@"\[\[([^\]|]+)(?:\|([^\]]*))?\]\]")]
        private static partial Regex WikiLinkRegex();

        [GeneratedRegex(@"\[https?://\S+\s+([^\]]+)\]")]
        private static partial Regex ExternalLinkRegex();

        [GeneratedRegex(@"<[^>]+>")]
        private static partial Regex HtmlTagRegex();

        [GeneratedRegex(@"\s+")]
        private static partial Regex WhitespaceRegex();

        [GeneratedRegex(@"^(\d+(?:[.,]\d+)?)\s*[-–]\s*\d+(?:[.,]\d+)?")]
        private static partial Regex RangeRegex();

        [GeneratedRegex(@"^(?:dkg|kg|g|ml|dl|l|ks|lžíc\w*|lžič\w*|hrnk\w*|hrnek|špetk\w*|stroužk\w*|tbsp|tsp|tablespoons?|teaspoons?|cups?|oz|ounces?|lbs?|pounds?|cloves?|pinch(?:es)?)\b\.?", RegexOptions.IgnoreCase)]
        private static partial Regex UnitRegex();

        [GeneratedRegex(@"surovin|ingredienc|ingredient|přísad|potřeb|složen", RegexOptions.IgnoreCase)]
        private static partial Regex IngredientHeadingRegex();

        [GeneratedRegex(@"postup|příprav|návod|procedure|direction|instruction|method|jak na|vaření|recept", RegexOptions.IgnoreCase)]
        private static partial Regex StepHeadingRegex();
    }
}
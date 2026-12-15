using MobilniKucharka.Services;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MobilniKucharka.Classes.Recipe.Sharing
{
    public static class RecipeLinkShareService
    {
        private const string RepoOwner = "OndyMikula";
        private const string RepoName = "MobilniKucharka-SharedRecipes";
        private const string BranchName = "main";
        private const string LogService = "RecipeShare";
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

        private static HttpRequestMessage CreateGitHubRequest(HttpMethod method, string url, object? payload = null)
        {
            var request = new HttpRequestMessage(method, url);
            request.Headers.Add("Authorization", $"Bearer {Secrets.GitHubShareToken}");
            request.Headers.Add("User-Agent", "MobilniKucharka-App");
            request.Headers.Add("Accept", "application/vnd.github+json");

            if (payload != null)
                request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");

            return request;
        }

        public static async Task<string?> ShareViaLinkAsync(Recipe recipe)
        {
            try
            {
                if (!AesGcm.IsSupported)
                {
                    AppLog.WriteError(AppErrorCodes.ShareCrypto, LogService, "AES-GCM not supported on this device");
                    return null;
                }

                await CleanupExpiredLinksAsync();

                string? photoBase64 = null;
                if (!string.IsNullOrWhiteSpace(recipe.ImageUrl) && File.Exists(recipe.ImageUrl))
                {
                    byte[] bytes = await File.ReadAllBytesAsync(recipe.ImageUrl);
                    photoBase64 = Convert.ToBase64String(bytes);
                }

                DateTime expiresUtc = DateTime.UtcNow.AddDays(1);

                var shared = new SharedRecipeLinkData
                {
                    Name_CS = recipe.Name_CS,
                    Name_EN = recipe.Name_EN,
                    DescriptionText = recipe.DescriptionText,
                    IngredientsRaw = recipe.IngredientsRaw,
                    ContentLanguage = recipe.ContentLanguage,
                    DescriptionLanguage = recipe.DescriptionLanguage,
                    StepsJson_CS = recipe.StepsJson_CS,
                    StepsJson_EN = recipe.StepsJson_EN,
                    EquipmentJson = recipe.EquipmentJson,
                    DietaryFlagsJson = recipe.DietaryFlagsJson,
                    Attribution = recipe.Attribution,
                    TagsJson = recipe.TagsJson,
                    Protein = recipe.Protein,
                    Carbs = recipe.Carbs,
                    Fat = recipe.Fat,
                    Sugar = recipe.Sugar,
                    IsNutritionEstimated = recipe.IsNutritionEstimated,
                    ManualCost = recipe.ManualCost,
                    PrepTime = recipe.PrepTime,
                    ServingSize = recipe.ServingSize,
                    PhotoBase64 = photoBase64,
                    ExpiresAtUtc = expiresUtc
                };

                string guid = Guid.NewGuid().ToString("N");
                byte[] key = RecipeLinkCrypto.NewKey();
                var envelope = RecipeLinkCrypto.Encrypt(
                    JsonSerializer.Serialize(shared), key, guid, expiresUtc.ToString("O", CultureInfo.InvariantCulture));

                string contentBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope)));
                var payload = new { message = $"Sdílený recept {guid}", content = contentBase64, branch = BranchName };

                string url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/contents/recipes/{guid}.json";
                using var response = await LoggedHttp.SendAsync(_httpClient, LogService,
                    () => CreateGitHubRequest(HttpMethod.Put, url, payload), failureCode: AppErrorCodes.ShareHttp, retry: false);
                if (!response.IsSuccessStatusCode) return null;

                return $"https://ondymikula.github.io/recipe.html?id={guid}#k={RecipeLinkCrypto.KeyToText(key)}";
            }
            catch (Exception ex)
            {
                LoggedHttp.LogUnlessHttp(AppErrorCodes.ShareIo, LogService, "ShareViaLinkAsync failed", ex);
                return null;
            }
        }

        public static async Task<Recipe?> ImportFromLinkAsync(string guid, string? keyText)
        {
            try
            {
                string rawUrl = $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{BranchName}/recipes/{guid}.json";
                using var getResponse = await LoggedHttp.GetAsync(_httpClient, LogService, rawUrl, failureCode: AppErrorCodes.ShareHttp);
                if (getResponse == null || !getResponse.IsSuccessStatusCode) return null;

                string json = await getResponse.Content.ReadAsStringAsync();
                using var doc = JsonDocument.Parse(json);

                SharedRecipeLinkData? shared;
                if (doc.RootElement.TryGetProperty("Expires", out _))
                {
                    var envelope = JsonSerializer.Deserialize<RecipeLinkCrypto.Envelope>(json);
                    if (envelope == null) return null;

                    if (DateTime.TryParse(envelope.Expires, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expires)
                        && expires < DateTime.UtcNow)
                    {
                        await DeleteSharedFileAsync(guid);
                        return null;
                    }

                    // chybí/špatný klíč: soubor se nemaže, odkaz jde zkusit znovu
                    if (string.IsNullOrWhiteSpace(keyText) || !RecipeLinkCrypto.TryKeyFromText(keyText, out var key)) return null;

                    string? plaintext = RecipeLinkCrypto.TryDecrypt(envelope, key, guid);
                    if (plaintext == null) return null;

                    shared = JsonSerializer.Deserialize<SharedRecipeLinkData>(plaintext);
                }
                else
                {
                    // starší nešifrované odkazy, po přechodném období odstranit
                    shared = JsonSerializer.Deserialize<SharedRecipeLinkData>(json);
                    if (shared != null && shared.ExpiresAtUtc < DateTime.UtcNow)
                    {
                        await DeleteSharedFileAsync(guid);
                        return null;
                    }
                }

                if (shared == null) return null;

                string? photoPath = null;
                if (!string.IsNullOrWhiteSpace(shared.PhotoBase64))
                {
                    byte[] bytes = Convert.FromBase64String(shared.PhotoBase64);
                    photoPath = Path.Combine(FileSystem.AppDataDirectory, $"{Guid.NewGuid()}_odkaz_recept.jpg");
                    await File.WriteAllBytesAsync(photoPath, bytes);
                }

                var recipe = new Recipe
                {
                    Name_CS = shared.Name_CS,
                    Name_EN = shared.Name_EN,
                    DescriptionText = shared.DescriptionText,
                    IngredientsRaw = shared.IngredientsRaw,
                    ContentLanguage = string.IsNullOrWhiteSpace(shared.ContentLanguage) ? "cs" : shared.ContentLanguage,
                    DescriptionLanguage = string.IsNullOrWhiteSpace(shared.DescriptionLanguage) ? "cs" : shared.DescriptionLanguage,
                    StepsJson_CS = shared.StepsJson_CS,
                    StepsJson_EN = shared.StepsJson_EN,
                    EquipmentJson = shared.EquipmentJson,
                    Attribution = shared.Attribution ?? string.Empty,
                    TagsJson = shared.TagsJson ?? "[]",
                    DietaryFlagsJson = shared.DietaryFlagsJson,
                    Protein = shared.Protein,
                    Carbs = shared.Carbs,
                    Fat = shared.Fat,
                    Sugar = shared.Sugar,
                    IsNutritionEstimated = shared.IsNutritionEstimated,
                    ManualCost = shared.ManualCost,
                    PrepTime = shared.PrepTime,
                    ServingSize = shared.ServingSize,
                    Category = "Vytvořené recepty",
                    ImageUrl = photoPath ?? ""
                };

                await DeleteSharedFileAsync(guid);

                return recipe;
            }
            catch (Exception ex)
            {
                LoggedHttp.LogUnlessHttp(AppErrorCodes.ShareJson, LogService, "ImportFromLinkAsync failed", ex);
                return null;
            }
        }

        private static async Task DeleteSharedFileAsync(string guid)
        {
            try
            {
                string url = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/contents/recipes/{guid}.json";

                using var getResponse = await LoggedHttp.SendAsync(_httpClient, LogService,
                    () => CreateGitHubRequest(HttpMethod.Get, url), failureCode: AppErrorCodes.ShareHttp);
                if (!getResponse.IsSuccessStatusCode) return;

                string metaJson = await getResponse.Content.ReadAsStringAsync();
                var meta = JsonSerializer.Deserialize<JsonElement>(metaJson);
                string sha = meta.GetProperty("sha").GetString() ?? "";

                var deletePayload = new { message = $"Smazat recept {guid}", sha, branch = BranchName };

                // DELETE se neopakuje
                using var deleteResponse = await LoggedHttp.SendAsync(_httpClient, LogService,
                    () => CreateGitHubRequest(HttpMethod.Delete, url, deletePayload), failureCode: AppErrorCodes.ShareHttp, retry: false);
            }
            catch (Exception ex)
            {
                // Smazání se nezdařilo -> zůstane na příští úklid podle expirace
                LoggedHttp.LogUnlessHttp(AppErrorCodes.ShareJson, LogService, "delete failed", ex);
            }
        }

        private static bool IsExpired(string json)
        {
            try
            {
                using var doc = JsonDocument.Parse(json);
                var root = doc.RootElement;

                if (root.TryGetProperty("Expires", out var expiresProp))
                    return DateTime.TryParse(expiresProp.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var expires)
                           && expires < DateTime.UtcNow;

                return root.TryGetProperty("ExpiresAtUtc", out var legacyProp)
                       && legacyProp.TryGetDateTime(out var legacy) && legacy < DateTime.UtcNow;
            }
            catch (JsonException ex)
            {
                AppLog.WriteWarn(AppErrorCodes.ShareJson, LogService, $"shared file unreadable ({ex.GetType().Name}), kept");
                return false;
            }
        }

        private static async Task CleanupExpiredLinksAsync()
        {
            try
            {
                string listUrl = $"https://api.github.com/repos/{RepoOwner}/{RepoName}/contents/recipes";

                using var listResponse = await LoggedHttp.SendAsync(_httpClient, LogService,
                    () => CreateGitHubRequest(HttpMethod.Get, listUrl), failureCode: AppErrorCodes.ShareHttp);
                if (!listResponse.IsSuccessStatusCode) return;

                string listJson = await listResponse.Content.ReadAsStringAsync();
                var files = JsonSerializer.Deserialize<List<JsonElement>>(listJson) ?? [];

                foreach (var file in files)
                {
                    string name = file.GetProperty("name").GetString() ?? "";
                    if (!name.EndsWith(".json")) continue;

                    string guid = name.Replace(".json", "");
                    string rawUrl = $"https://raw.githubusercontent.com/{RepoOwner}/{RepoName}/{BranchName}/recipes/{name}";

                    using var contentResponse = await LoggedHttp.GetAsync(_httpClient, LogService, rawUrl, failureCode: AppErrorCodes.ShareHttp);
                    if (!contentResponse.IsSuccessStatusCode) continue;

                    string json = await contentResponse.Content.ReadAsStringAsync();

                    if (IsExpired(json))
                        await DeleteSharedFileAsync(guid);
                }
            }
            catch (Exception ex)
            {
                // Úklid se nezdařil -> zkusí se při dalším sdílení
                LoggedHttp.LogUnlessHttp(AppErrorCodes.ShareJson, LogService, "cleanup failed", ex);
            }
        }
    }
}
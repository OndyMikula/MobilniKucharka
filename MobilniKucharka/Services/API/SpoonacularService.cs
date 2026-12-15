using MobilniKucharka.Classes.Recipe;
using MobilniKucharka.Services.Recipes;
using SQLite;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace MobilniKucharka.Services.API
{
    //spoonacular - "stahovat si recepty ze Spoonacularu
    public partial class SpoonacularService(string dbPath)
    {
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
        private readonly SQLiteAsyncConnection _db = new(dbPath);
        private static readonly string ApiKey = Secrets.SpoonacularApiKey;

        public async Task<Recipe?> GetRecipeWithCacheAsync(int spoonacularId, string? translatedNameCs = null)
        {
            var cached = await _db.Table<Recipe>()
                                 .Where(r => r.ExternalSourceId == $"spoon_{spoonacularId}")
                                 .FirstOrDefaultAsync();

            if (cached != null)
            {
                return cached;
            }

            if (!SpoonacularQuotaService.HasSearchQuota())
            {
                AppLog.WriteWarn(AppErrorCodes.SpoonacularQuota, "Spoonacular", "recipe detail skipped, daily quota low");
                return null;
            }

            string url = $"https://api.spoonacular.com/recipes/{spoonacularId}/information?apiKey={ApiKey}&includeNutrition=true";
            try
            {
                // Bez opakování: každé volání stojí sdílenou denní kvótu
                using var response = await LoggedHttp.GetAsync(_httpClient, "Spoonacular", url, failureCode: AppErrorCodes.SpoonacularHttp, retry: false);
                SpoonacularQuotaService.UpdateFromResponseHeaders(response);

                if (!response.IsSuccessStatusCode)
                {
                    return null;
                }

                var contentString = await LoggedHttp.ReadJsonAsync(response, "Spoonacular");
                if (contentString == null)
                {
                    return null;
                }

                var data = JsonSerializer.Deserialize<JsonElement>(contentString);

                var stepsJson = ExtractSteps(data);
                var spoonacularEquipment = ExtractRequiredEquipment(data);

                var recipe = new Recipe
                {
                    ExternalSourceId = $"spoon_{spoonacularId}",
                    Name_EN = data.GetProperty("title").GetString() ?? "",
                    Name_CS = translatedNameCs ?? string.Empty,
                    PrepTime = data.GetProperty("readyInMinutes").GetInt32(),
                    ImageUrl = LargestImage(data.GetProperty("image").GetString() ?? ""),
                    SourceUrl = ExtractSourceUrl(data),

                    Protein = ExtractNutrient(data, "Protein"),
                    Carbs = ExtractNutrient(data, "Carbohydrates"),
                    Fat = ExtractNutrient(data, "Fat"),
                    Sugar = ExtractNutrient(data, "Sugar"),

                    StepsJson_EN = stepsJson,
                    IngredientsRaw = ExtractIngredientsRaw(data),
                    ContentLanguage = "en",
                    DescriptionLanguage = "en",

                    ServingSize = data.TryGetProperty("servings", out var servingsProp) && servingsProp.GetInt32() > 0
                        ? servingsProp.GetInt32()
                        : 0,
                    EquipmentJson = "[]",
                    DietaryFlagsJson = ExtractDiets(data),
                    // Skutečné vybavení ze Spoonacularu, heuristika z textu jen jako záloha
                    RequiredEquipment = spoonacularEquipment.Count > 0
                        ? spoonacularEquipment
                        : RequiredEquipmentAnalysisService.InferRequiredEquipment(string.Join(" ", JsonSerializer.Deserialize<List<string>>(stepsJson) ?? []))
                };

                await _db.InsertAsync(recipe);
                return recipe;
            }
            catch (Exception ex)
            {
                LoggedHttp.LogUnlessHttp(AppErrorCodes.SpoonacularJson, "Spoonacular", $"recipe {spoonacularId} failed", ex);
                return null;
            }
        }

        // Hledání receptů podle textového dotazu (dotaz už bývá anglicky - viz RecipeSearchService,
        // který ho před voláním přeloží). Vrací jen lehká data (id/název/obrázek) - plné detaily se
        // dotáhnou (a rovnou uloží do DB, viz GetRecipeWithCacheAsync) až po výběru receptu.
        public static async Task<List<ExternalRecipeSearchResult>> SearchRecipesAsync(string query, string? diet, CancellationToken cancellationToken)
        {
            if (!SpoonacularQuotaService.HasSearchQuota())
            {
                AppLog.WriteWarn(AppErrorCodes.SpoonacularQuota, "Spoonacular", "search skipped, daily quota low");
                return [];
            }

            string dietParam = string.IsNullOrWhiteSpace(diet) ? "" : $"&diet={Uri.EscapeDataString(diet)}";
            string url = $"https://api.spoonacular.com/recipes/complexSearch?apiKey={ApiKey}&query={Uri.EscapeDataString(query)}&number=100{dietParam}";

            try
            {
                using var response = await LoggedHttp.GetAsync(_httpClient, "Spoonacular", url, AppErrorCodes.SpoonacularHttp, retry: false, cancellationToken: cancellationToken);
                SpoonacularQuotaService.UpdateFromResponseHeaders(response);
                if (!response.IsSuccessStatusCode) return [];

                var contentString = await LoggedHttp.ReadJsonAsync(response, "Spoonacular", cancellationToken);
                if (contentString == null) return [];

                var root = JsonSerializer.Deserialize<JsonElement>(contentString);
                if (!root.TryGetProperty("results", out var results) || results.ValueKind != JsonValueKind.Array)
                    return [];

                var list = new List<ExternalRecipeSearchResult>();
                foreach (var item in results.EnumerateArray())
                {
                    list.Add(new ExternalRecipeSearchResult
                    {
                        Source = ExternalRecipeSource.Spoonacular,
                        ExternalId = item.TryGetProperty("id", out var idProp) ? idProp.GetInt32().ToString() : "",
                        Name = item.TryGetProperty("title", out var titleProp) ? titleProp.GetString() ?? "" : "",
                        ImageUrl = item.TryGetProperty("image", out var imgProp) ? imgProp.GetString() ?? "" : ""
                    });
                }
                return list;
            }
            catch (OperationCanceledException)
            {
                throw; // ať volající pozná rozdíl mezi timeoutem a "nic se nenašlo"
            }
            catch (Exception ex)
            {
                LoggedHttp.LogUnlessHttp(AppErrorCodes.SpoonacularJson, "Spoonacular", "search parse failed", ex);
                return [];
            }
        }

        private static double ExtractNutrient(JsonElement root, string nutrientName)
        {
            try
            {
                var nutrients = root.GetProperty("nutrition").GetProperty("nutrients");
                foreach (var n in nutrients.EnumerateArray())
                {
                    if (n.GetProperty("name").GetString() == nutrientName)
                        return n.GetProperty("amount").GetDouble();
                }
            }
            catch (Exception ex) { AppLog.WriteError(AppErrorCodes.SpoonacularJson, "Spoonacular", "extract failed", ex); }
            return 0;
        }

        // Vlastní zdroj receptu, jinak jeho stránka na Spoonacularu
        private static string ExtractSourceUrl(JsonElement root)
        {
            foreach (string name in new[] { "sourceUrl", "spoonacularSourceUrl" })
            {
                if (root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(prop.GetString()))
                    return prop.GetString()!;
            }

            return string.Empty;
        }

        // Velikost obrázku v URL
        [GeneratedRegex(@"-\d+x\d+(\.\w+)$")]
        private static partial Regex ImageSizeRegex();

        // Největší velikost od Spoonacularu (636x393), jen pro jejich adresy
        private static string LargestImage(string url) =>
            url.Contains("spoonacular.com", StringComparison.OrdinalIgnoreCase) ? ImageSizeRegex().Replace(url, "-636x393$1") : url;

        private static string ExtractSteps(JsonElement root)
        {
            var stepsList = new List<string>();
            try
            {
                var analyzedInstructions = root.GetProperty("analyzedInstructions");
                if (analyzedInstructions.GetArrayLength() > 0)
                {
                    var steps = analyzedInstructions[0].GetProperty("steps");
                    foreach (var s in steps.EnumerateArray())
                    {
                        stepsList.Add(s.GetProperty("step").GetString() ?? "");
                    }
                }
            }
            catch (Exception ex) { AppLog.WriteError(AppErrorCodes.SpoonacularJson, "Spoonacular", "extract failed", ex); }
            return JsonSerializer.Serialize(stepsList);
        }

        private static readonly Dictionary<string, string> SpoonacularEquipmentMap = new(StringComparer.OrdinalIgnoreCase)
        {
            ["oven"] = "Trouba",
            ["frying pan"] = "Sporák",
            ["pan"] = "Sporák",
            ["sauce pan"] = "Sporák",
            ["saucepan"] = "Sporák",
            ["pot"] = "Sporák",
            ["stove"] = "Sporák",
            ["skillet"] = "Sporák",
            ["wok"] = "Sporák",
            ["kettle"] = "Konvice",
            ["microwave"] = "Mikrovlnka",
        };

        // Spoonacular vrací u každého kroku pole "equipment" (reálné, ne odhadované) - mapuje se na
        // stejné čtyři kategorie jako v onboardingu, cokoliv jiného (mísa, metla...) se ignoruje.
        private static List<string> ExtractRequiredEquipment(JsonElement root)
        {
            var found = new HashSet<string>();
            try
            {
                var analyzedInstructions = root.GetProperty("analyzedInstructions");
                if (analyzedInstructions.GetArrayLength() > 0)
                {
                    var steps = analyzedInstructions[0].GetProperty("steps");
                    foreach (var s in steps.EnumerateArray())
                    {
                        if (s.TryGetProperty("equipment", out var equipmentArray) && equipmentArray.ValueKind == JsonValueKind.Array)
                        {
                            foreach (var eq in equipmentArray.EnumerateArray())
                            {
                                string name = eq.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? "" : "";
                                if (SpoonacularEquipmentMap.TryGetValue(name.Trim(), out var mapped))
                                    found.Add(mapped);
                            }
                        }
                    }
                }
            }
            catch (Exception ex) { AppLog.WriteError(AppErrorCodes.SpoonacularJson, "Spoonacular", "extract failed", ex); }
            return [.. found];
        }

        // Sestaví IngredientsRaw ve stejném formátu "Název|Množství", jaký používá MealDB import
        // i ruční tvorba receptu (viz CreateRecipePage.TriggerAutoSaveAsync) - tedy jméno a
        // množství oddělené "|", jedna surovina na řádek. Množství bereme z "measures.metric" (ne
        // "measures.us"), aby jednotky (g/ml/kg/l) odpovídaly tomu, co aplikace jinde umí parsovat
        // (viz NutritionEstimationService.ConvertToProductUnit/DetectUnitFamily).
        private static string ExtractIngredientsRaw(JsonElement root)
        {
            var lines = new List<string>();
            try
            {
                if (!root.TryGetProperty("extendedIngredients", out var ingredients) || ingredients.ValueKind != JsonValueKind.Array)
                    return string.Empty;

                foreach (var ing in ingredients.EnumerateArray())
                {
                    string name = ing.TryGetProperty("nameClean", out var nameCleanProp) && !string.IsNullOrWhiteSpace(nameCleanProp.GetString())
                        ? nameCleanProp.GetString()!
                        : ing.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? "" : "";

                    if (string.IsNullOrWhiteSpace(name)) continue;

                    double amount = 0;
                    string unit = "";

                    if (ing.TryGetProperty("measures", out var measures) && measures.TryGetProperty("metric", out var metric))
                    {
                        amount = metric.TryGetProperty("amount", out var amtProp) ? amtProp.GetDouble() : 0;
                        unit = metric.TryGetProperty("unitShort", out var unitProp) ? unitProp.GetString() ?? "" : "";
                    }

                    // Fallback na top-level "amount"/"unit", kdyby "measures.metric" chybělo.
                    if (amount <= 0 && ing.TryGetProperty("amount", out var fallbackAmountProp))
                    {
                        amount = fallbackAmountProp.GetDouble();
                        unit = ing.TryGetProperty("unit", out var fallbackUnitProp) ? fallbackUnitProp.GetString() ?? "" : unit;
                    }

                    string normalizedUnit = NormalizeMetricUnit(unit);
                    string amountText = amount > 0 ? $"{amount:0.##} {normalizedUnit}".Trim() : "";

                    lines.Add(string.IsNullOrWhiteSpace(amountText) ? name : $"{name}|{amountText}");
                }
            }
            catch (Exception ex) { AppLog.WriteError(AppErrorCodes.SpoonacularJson, "Spoonacular", "extract failed", ex); }
            return string.Join("\n", lines);
        }

        // Sjednotí Spoonacularovy metrické jednotky na tvar, který aplikace jinde rozpoznává
        // (g/kg/ml/l). Prázdná jednotka (kusové suroviny jako "1 vejce") se bere jako "ks".
        private static string NormalizeMetricUnit(string unit)
        {
            string normalized = unit.Trim().ToLowerInvariant();
            return normalized switch
            {
                "g" or "grams" or "gram" => "g",
                "kg" or "kilograms" or "kilogram" => "kg",
                "ml" or "milliliters" or "milliliter" => "ml",
                "l" or "liters" or "liter" => "l",
                "" => "ks",
                _ => normalized // neznámá jednotka (např. "clove") - necháme tak, ať je surovina aspoň vidět
            };
        }

        private static string ExtractDiets(JsonElement root)
        {
            var dietsList = new List<string>();
            try
            {
                if (root.GetProperty("vegetarian").GetBoolean()) dietsList.Add("Vegetarian");
                if (root.GetProperty("vegan").GetBoolean()) dietsList.Add("Vegan");
                if (root.GetProperty("glutenFree").GetBoolean()) dietsList.Add("GlutenFree");
                if (root.GetProperty("dairyFree").GetBoolean()) dietsList.Add("DairyFree");
            }
            catch (Exception ex) { AppLog.WriteError(AppErrorCodes.SpoonacularJson, "Spoonacular", "extract failed", ex); }
            return JsonSerializer.Serialize(dietsList);
        }
    }
}
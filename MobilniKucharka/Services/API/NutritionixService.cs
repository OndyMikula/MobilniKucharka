using System.Text;
using System.Text.Json;

namespace MobilniKucharka.Services.API
{
    //Nutritionix API "Bezplatný vývojářský tarif (Development Tier)" nabízí přístup k databázi
    //běžných potravin i restauračních menu a obsahuje pokročilé NLP (přirozené zpracování jazyka) pro analýzu textu
    //(např. text "1 banán a miska ovesných vloček" převede na přesná nutriční data)."
    public static class NutritionixService
    {
        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };
        private static readonly string AppId = Secrets.NutritionixAppId;
        private static readonly string ApiKey = Secrets.NutritionixApiKey;

        private static bool _keyWarningLogged;

        private static bool IsConfigured =>
            !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(ApiKey) &&
            !AppId.StartsWith("TVUJ_", StringComparison.Ordinal) && !ApiKey.StartsWith("TVUJ_", StringComparison.Ordinal);

        public static async Task<List<ParsedIngredient>?> ParseNaturalTextAsync(string queryText)
        {
            // Bez klíčů se síť nevolá, použije se lokální odhad
            if (!IsConfigured)
            {
                if (!_keyWarningLogged)
                {
                    _keyWarningLogged = true;
                    AppLog.WriteWarn(AppErrorCodes.NutritionixKey, "Nutritionix", "keys not configured, using local estimate");
                }
                return null;
            }

            var url = "https://trackapi.nutritionix.com/v2/natural/nutrients";
            var payload = new { query = queryText };

            try
            {
                using var response = await LoggedHttp.SendAsync(_httpClient, "Nutritionix", () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Post, url)
                    {
                        Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
                    };
                    request.Headers.Add("x-app-id", AppId);
                    request.Headers.Add("x-app-key", ApiKey);
                    return request;
                }, failureCode: AppErrorCodes.NutritionixHttp);

                if (!response.IsSuccessStatusCode) return null;

                var contentString = await LoggedHttp.ReadJsonAsync(response, "Nutritionix");
                if (contentString == null) return null;

                var root = JsonSerializer.Deserialize<JsonElement>(contentString);
                var parsedList = new List<ParsedIngredient>();

                if (root.TryGetProperty("foods", out var foods))
                {
                    foreach (var food in foods.EnumerateArray())
                    {
                        parsedList.Add(new ParsedIngredient
                        {
                            Name = food.GetProperty("food_name").GetString() ?? "",
                            WeightGrams = food.GetProperty("serving_weight_grams").GetDouble(),
                            Calories = food.GetProperty("nf_calories").GetDouble(),
                            Protein = food.GetProperty("nf_protein").GetDouble(),
                            Carbs = food.GetProperty("nf_total_carbohydrate").GetDouble(),
                            Fat = food.GetProperty("nf_total_fat").GetDouble(),
                            Sugar = food.TryGetProperty("nf_sugars", out var sugarProp) && sugarProp.ValueKind == JsonValueKind.Number
                            ? sugarProp.GetDouble()
                            : 0
                        });
                    }
                }
                return parsedList;
            }
            catch (Exception ex)
            {
                LoggedHttp.LogUnlessHttp(AppErrorCodes.NutritionixJson, "Nutritionix", "parse failed", ex);
                return null;
            }
        }
    }

    public class ParsedIngredient
    {
        public string Name { get; set; } = string.Empty;
        public double WeightGrams { get; set; }
        public double Calories { get; set; }
        public double Protein { get; set; }
        public double Carbs { get; set; }
        public double Fat { get; set; }
        public double Sugar { get; set; }
    }
}
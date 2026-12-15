using MobilniKucharka.Classes.Recipe;
using MobilniKucharka.Classes.Recipe.Sources;
using MobilniKucharka.Services.Utilities;
using System.Text.Json;

namespace MobilniKucharka.Services.Recipes
{
    // Vestavěné recepty z Resources/Raw, bez sítě
    public static class TraditionalRecipeStore
    {
        private const string ImagesAssetName = "traditional_images_cs.json";

        // Dřívější soubor vyhrává při stejném Id
        private static readonly string[] AssetNames =
        [
            "traditional_recipes_wikibooks_cs.json",
            "traditional_recipes_other_cs.json",
            "traditional_recipes_manual_cs.json",
            "traditional_recipes_cs.json"
        ];

        private static List<BakedRecipe>? _items;
        private static readonly SemaphoreSlim _lock = new(1, 1);

        public static async Task<List<BakedRecipe>> LoadAsync()
        {
            if (_items != null) return _items;

            await _lock.WaitAsync();
            try
            {
                if (_items != null) return _items;

                var items = new List<BakedRecipe>();

                foreach (string assetName in AssetNames)
                {
                    try
                    {
                        using var stream = await FileSystem.OpenAppPackageFileAsync(assetName);
                        var loaded = await JsonSerializer.DeserializeAsync<List<BakedRecipe>>(stream) ?? [];
                        items.AddRange(loaded.Where(l => items.All(i => i.Id != l.Id)));
                    }
                    catch (Exception ex)
                    {
                        AppLog.WriteError(AppErrorCodes.WikiParse, "TraditionalStore", $"{assetName} failed to load", ex);
                    }
                }

                await ApplyImagesAsync(items);

                _items = items;
                return _items;
            }
            finally
            {
                _lock.Release();
            }
        }

        private static async Task ApplyImagesAsync(List<BakedRecipe> items)
        {
            try
            {
                using var stream = await FileSystem.OpenAppPackageFileAsync(ImagesAssetName);
                var images = await JsonSerializer.DeserializeAsync<List<BakedImage>>(stream) ?? [];

                foreach (var image in images)
                {
                    var recipe = items.FirstOrDefault(i => i.Id == image.Id);
                    if (recipe == null) continue;

                    recipe.ImageFile = image.File;
                    recipe.ImageAttribution = image.Attribution;
                }
            }
            catch (Exception ex)
            {
                AppLog.WriteWarn(AppErrorCodes.WikiParse, "TraditionalStore", $"{ImagesAssetName} not loaded ({ex.GetType().Name})");
            }
        }

        public static bool IsTip(BakedRecipe recipe) => recipe.Tags?.Contains(RecipeTags.Tips) == true;

        public static async Task<BakedRecipe?> GetAsync(string id) =>
            (await LoadAsync()).FirstOrDefault(b => b.Id == id);

        // Tipy se ve vyhledávání receptů nezobrazují
        public static async Task<List<BakedRecipe>> SearchAsync(string rawQuery, string englishQuery)
        {
            var items = await LoadAsync();
            string[] tokens = Tokens(rawQuery);
            string[] englishTokens = Tokens(englishQuery);
            if (tokens.Length == 0) return [];

            return [.. items.Where(b => !IsTip(b) && Matches(b, tokens, englishTokens))];
        }

        private static string[] Tokens(string text) =>
            TextNormalizationHelper.NormalizeForComparison(text).Split(' ', StringSplitOptions.RemoveEmptyEntries);

        // Bez diakritiky, velikosti písmen a pořadí slov; i podle aliasů
        private static bool Matches(BakedRecipe recipe, string[] tokens, string[] englishTokens)
        {
            string english = TextNormalizationHelper.NormalizeForComparison(recipe.EnglishName ?? string.Empty);

            foreach (string name in new[] { recipe.CzechName }.Concat(recipe.Aliases))
            {
                string normalized = TextNormalizationHelper.NormalizeForComparison(name);
                if (tokens.All(t => normalized.Contains(t) || english.Contains(t))) return true;
            }

            return english.Length > 0 && englishTokens.Length > 0 && englishTokens.All(t => english.Contains(t));
        }

        private const string ImagesFolder = "recipes_previews";

        // Obrázek z assetu do AppData, ať ho umí zobrazit karta i detail
        public static async Task<string> CopyImageAsync(BakedRecipe baked)
        {
            if (string.IsNullOrEmpty(baked.ImageFile)) return string.Empty;

            string target = Path.Combine(FileSystem.AppDataDirectory, baked.ImageFile);
            if (File.Exists(target)) return target;

            foreach (string assetPath in new[] { $"{ImagesFolder}/{baked.ImageFile}", $"{ImagesFolder}\\{baked.ImageFile}", baked.ImageFile })
            {
                try
                {
                    using var source = await FileSystem.OpenAppPackageFileAsync(assetPath);
                    using var destination = File.Create(target);
                    await source.CopyToAsync(destination);
                    return target;
                }
                catch (Exception)
                {
                    // Zkusí se další cesta; nedokončený soubor se smaže
                    if (File.Exists(target)) File.Delete(target);
                }
            }

            AppLog.WriteError(AppErrorCodes.ImgRead, "TraditionalStore", $"image {baked.ImageFile} not found in assets");
            return string.Empty;
        }

        public static Recipe ToRecipe(BakedRecipe baked)
        {
            var tags = baked.Tags ?? [RecipeTags.TraditionalCzech];

            var recipe = new Recipe
            {
                Name_CS = baked.CzechName,
                Name_EN = baked.EnglishName ?? string.Empty,
                ExternalSourceId = $"wiki_{baked.Id}",
                Category = tags.FirstOrDefault() ?? string.Empty,
                SourceUrl = baked.SourceUrl,
                Attribution = string.Join("\n", new[] { baked.Attribution, baked.ImageAttribution }.Where(s => !string.IsNullOrWhiteSpace(s))),
                DescriptionText = baked.Description,
                IngredientsRaw = baked.IngredientsRaw,
                ContentLanguage = baked.Language,
                DescriptionLanguage = baked.Language,
                EquipmentJson = "[]",
                DietaryFlagsJson = "[]",
                Tags = [.. tags]
            };

            if (baked.Language == "cs") recipe.Steps_CS = [.. baked.Steps];
            else recipe.Steps_EN = [.. baked.Steps];

            recipe.RequiredEquipment = RequiredEquipmentAnalysisService.InferRequiredEquipment(string.Join(" ", baked.Steps));

            var pairs = baked.IngredientsRaw
                .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                .Select(l => l.Split('|'))
                .Select(p => (Name: p[0], Amount: p.ElementAtOrDefault(1) ?? string.Empty))
                .Where(p => p.Amount.Length > 0)
                .ToList();

            var (protein, carbs, fat, sugar) = NutritionEstimationService.EstimateNutrition(pairs);
            recipe.Protein = protein;
            recipe.Carbs = carbs;
            recipe.Fat = fat;
            recipe.Sugar = sugar;
            recipe.IsNutritionEstimated = true;

            return recipe;
        }
    }
}
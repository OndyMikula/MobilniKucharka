using MobilniKucharka.Classes.Recipe;
using MobilniKucharka.Services.Cache;
using MobilniKucharka.Services.Recipes;

namespace MobilniKucharka.Services.Data
{
    public partial class BudgetPlannerService
    {
        // Z vestavěných dat do DB až při otevření; isTemp = skrytý do "Uložit"
        public async Task<Recipe?> GetOrImportTraditionalRecipeAsync(string id, bool isTemp = true)
        {
            await EnsureInitializedAsync();

            string externalId = $"wiki_{id}";
            var existing = await _db.Table<Recipe>().Where(r => r.ExternalSourceId == externalId).FirstOrDefaultAsync();
            if (existing != null) return existing;

            var baked = await TraditionalRecipeStore.GetAsync(id);
            if (baked == null) return null;

            var recipe = TraditionalRecipeStore.ToRecipe(baked);
            recipe.ImageUrl = await TraditionalRecipeStore.CopyImageAsync(baked);
            recipe.IsSearchTemp = isTemp;
            await _db.InsertAsync(recipe);
            RecipeListCache.Invalidate();
            return recipe;
        }
    }
}
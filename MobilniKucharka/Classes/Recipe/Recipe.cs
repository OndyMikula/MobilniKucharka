using MobilniKucharka.Services;
using SQLite;
using System.Text.Json;

namespace MobilniKucharka.Classes.Recipe
{
    public class Recipe
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        public string Name_CS { get; set; } = string.Empty;
        public string Name_EN { get; set; } = string.Empty;

        // Nutriční hodnoty
        public int PrepTime { get; set; }
        public double Protein { get; set; }
        public double Carbs { get; set; }
        public double Fat { get; set; }
        public double Sugar { get; set; }

        public string ImageUrl { get; set; } = string.Empty;

        // Celá fotka (zdroj ořezu), výřez "x;y;w;h" a původní obrázek pro návrat
        public string ImageSourcePath { get; set; } = string.Empty;
        public string ImageCrop { get; set; } = string.Empty;
        public string OriginalImageUrl { get; set; } = string.Empty;

        //User actions
        public double ManualCost { get; set; }
        public double Rating { get; set; } = 0.0; // Podpora pro půlhvězdičky (např. 3.5)
        public bool IsDraft { get; set; } = false; // TRUE = Rozepsaný recept (pro auto-save)
        public int? BookmarkId { get; set; } // Do které záložky patří (null = do žádné, "Oblíbené" bude mít pevné ID)
        public string Category { get; set; } = string.Empty; // Kategorie receptu (např. "Vytvořené recepty", "Oblíbené", "Snídaně", "Večeře" apod.)

        //User created recipe data
        public string DescriptionText { get; set; } = string.Empty; // Popis receptu (např. "Tento recept je rychlý a jednoduchý.")
        public bool IsNutritionEstimated { get; set; } // TRUE = Nutriční hodnoty jsou odhadnuté, FALSE = Nutriční hodnoty jsou přesné (např. z API)
        public int ServingSize { get; set; }
        public string IngredientsRaw { get; set; } = string.Empty; // Suroviny (např. "1 vejce|1 ks\nMouka|200 g")

        // Jazyk NAPSANÉHO (nikdy nepřekládaného) IngredientsRaw - historický název pole ("Content")
        // zůstává kvůli existujícím datům, ale od zavedení DescriptionLanguage níž pokrývá JEN
        // suroviny, ne popis. Recept může mít suroviny a popis každé v jiném jazyce - proto dvě
        // oddělená pole, ne jedno společné.
        public string ContentLanguage { get; set; } = string.Empty;

        // Jazyk NAPSANÉHO DescriptionText - nezávislé na ContentLanguage (surovinách), viz výše.
        public string DescriptionLanguage { get; set; } = string.Empty;
        public string StepsRaw { get; set; } = string.Empty; // Postup (např. "1. Smíchejte ingredience.\n2. Pečte 20 minut.")

        // UKLÁDÁNÍ DO DB: JSON řetězce pro češtinu i angličtinu
        public string StepsJson_CS { get; set; } = "[]";
        public string StepsJson_EN { get; set; } = "[]";
        public string StepsJson { get; set; } = string.Empty;

        public string EquipmentJson { get; set; } = "[]";
        public string DietaryFlagsJson { get; set; } = "[]";

        public string SourceUrl { get; set; } = string.Empty;
        public string ExternalSourceId { get; set; } = string.Empty;
        public string Attribution { get; set; } = string.Empty;
        public string TagsJson { get; set; } = "[]";

        // Recept dočasně uložený ze SearchPage (zobrazený přes "Detail", ale zatím NEimportovaný).
        // Takové recepty se smažou při dalším spuštění internetového hledání (viz
        // BudgetPlannerService.DeleteSearchTempRecipesAsync) a nezobrazují se v hlavním seznamu ani
        // v lokálním hledání (viz GetPlanAsync/SearchRecipesAsync). Tlačítko "Uložit" přepne na false.
        public bool IsSearchTemp { get; set; } = false;

        // PRO PRÁCI V KÓDU: Automatická serializace/deserializace
        [Ignore]
        public string Name
        {
            get
            {
                string currentLang = Preferences.Default.Get("AppLanguageCode", "cs");
                string primary = currentLang == "cs" ? Name_CS : Name_EN;
                string fallback = currentLang == "cs" ? Name_EN : Name_CS;
                return !string.IsNullOrWhiteSpace(primary) ? primary : fallback;
            }
        }

        [Ignore]
        public bool HasPrepTime => PrepTime > 0;

        private List<string>? _stepsCs;
        [Ignore]
        public List<string> Steps_CS
        {
            get
            {
                if (_stepsCs == null)
                {
                    try { _stepsCs = string.IsNullOrEmpty(StepsJson_CS) ? [] : JsonSerializer.Deserialize<List<string>>(StepsJson_CS) ?? []; }
                    catch (JsonException ex) { AppLog.WriteError(AppErrorCodes.RecipeJson, "Recipe", $"StepsJson_CS unreadable (recipe {Id})", ex); _stepsCs = []; }
                }
                return _stepsCs;
            }
            set
            {
                _stepsCs = value;
                StepsJson_CS = JsonSerializer.Serialize(value);
            }
        }

        private List<string>? _stepsEn;
        [Ignore]
        public List<string> Steps_EN
        {
            get
            {
                if (_stepsEn == null)
                {
                    try { _stepsEn = string.IsNullOrEmpty(StepsJson_EN) ? [] : JsonSerializer.Deserialize<List<string>>(StepsJson_EN) ?? []; }
                    catch (JsonException ex) { AppLog.WriteError(AppErrorCodes.RecipeJson, "Recipe", $"StepsJson_EN unreadable (recipe {Id})", ex); _stepsEn = []; }
                }
                return _stepsEn;
            }
            set
            {
                _stepsEn = value;
                StepsJson_EN = JsonSerializer.Serialize(value);
            }
        }

        private List<string>? _equipment;
        [Ignore]
        public List<string> Equipment
        {
            get
            {
                _equipment ??= string.IsNullOrEmpty(EquipmentJson) ? [] : JsonSerializer.Deserialize<List<string>>(EquipmentJson) ?? [];
                return _equipment;
            }
            set
            {
                _equipment = value;
                EquipmentJson = JsonSerializer.Serialize(value);
            }
        }

        private List<string>? _dietaryFlags;
        public string RequiredEquipmentJson { get; set; } = "[]";

        private List<string>? _requiredEquipment;
        [Ignore]
        public List<string> RequiredEquipment
        {
            get
            {
                _requiredEquipment ??= string.IsNullOrEmpty(RequiredEquipmentJson) ? [] : JsonSerializer.Deserialize<List<string>>(RequiredEquipmentJson) ?? [];
                return _requiredEquipment;
            }
            set
            {
                _requiredEquipment = value;
                RequiredEquipmentJson = JsonSerializer.Serialize(value);
            }
        }

        [Ignore]
        public List<string> DietaryFlags
        {
            get
            {
                _dietaryFlags ??= string.IsNullOrEmpty(DietaryFlagsJson) ? [] : JsonSerializer.Deserialize<List<string>>(DietaryFlagsJson) ?? [];
                return _dietaryFlags;
            }
            set
            {
                _dietaryFlags = value;
                DietaryFlagsJson = JsonSerializer.Serialize(value);
            }
        }

        // Mělká kopie pro DISPLAY účely - EnsureRecipeLanguageAsync ji používá k vrácení přeložené
        // verze IngredientsRaw/DescriptionText, aniž by se cokoliv zapsalo zpět do DB.
        public Recipe ShallowClone() => (Recipe)MemberwiseClone();

        private List<string>? _tags;
        [Ignore]
        public List<string> Tags
        {
            get
            {
                if (_tags == null)
                {
                    try { _tags = string.IsNullOrEmpty(TagsJson) ? [] : JsonSerializer.Deserialize<List<string>>(TagsJson) ?? []; }
                    catch (JsonException ex) { AppLog.WriteError(AppErrorCodes.RecipeJson, "Recipe", $"TagsJson unreadable (recipe {Id})", ex); _tags = []; }
                }
                return _tags;
            }
            set
            {
                _tags = value;
                TagsJson = JsonSerializer.Serialize(value);
            }
        }
    }
}

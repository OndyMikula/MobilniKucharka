using MobilniKucharka.Classes;
using MobilniKucharka.Services;
using MobilniKucharka.Services.Utilities;
using System.Text.Json;

namespace MobilniKucharka.Translation.Content
{
    // Lokální slovník překladů kuchyňských pomůcek (Pánev <-> Pan apod.), uložený jako JSON v
    // AppDataDirectory - drží nejvýše MaxEntries nejpoužívanějších párů, sdílené napříč VŠEMI
    // recepty (na rozdíl od RecipeTranslationCache, vázané na jeden recept).
    public static class EquipmentTranslationService
    {
        private const string FileName = "equipment_translations.json";
        private const int MaxEntries = 30;

        private static List<EquipmentTranslationEntry>? _cache;
        private static readonly SemaphoreSlim _lock = new(1, 1);

        private static string FilePath => Path.Combine(FileSystem.AppDataDirectory, FileName);

        private static async Task<List<EquipmentTranslationEntry>> LoadAsync()
        {
            if (_cache != null) return _cache;

            await _lock.WaitAsync();
            try
            {
                if (_cache != null) return _cache;

                if (File.Exists(FilePath))
                {
                    try
                    {
                        string json = await File.ReadAllTextAsync(FilePath);
                        _cache = JsonSerializer.Deserialize<List<EquipmentTranslationEntry>>(json) ?? [];
                    }
                    catch (JsonException ex)
                    {
                        AppLog.WriteError(AppErrorCodes.EquipmentJson, "EquipmentTranslation", "equipment_translations.json is corrupted, starting empty", ex);
                        _cache = [];
                    }
                }
                else
                {
                    _cache = [];
                }

                return _cache;
            }
            finally
            {
                _lock.Release();
            }
        }

        private static async Task SaveAsync(List<EquipmentTranslationEntry> entries) =>
            await File.WriteAllTextAsync(FilePath, JsonSerializer.Serialize(entries));

        private static string Capitalize(string text)
        {
            text = text.Trim();
            return text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
        }

        // Vrátí přeložený název pomůcky. Neznámý pár zavolá DeepL jednou a uloží ho (case-insensitive
        // porovnání, nový záznam s velkým prvním písmenem). Vrátí původní text, pokud DeepL selže.
        public static async Task<string> TranslateEquipmentNameAsync(string name, string fromLang, string toLang)
        {
            string trimmed = name.Trim();
            if (string.IsNullOrWhiteSpace(trimmed)) return name;

            var entries = await LoadAsync();

            var existing = entries.FirstOrDefault(e =>
                string.Equals(fromLang == "cs" ? e.Name_CS : e.Name_EN, trimmed, StringComparison.OrdinalIgnoreCase));

            if (existing != null)
            {
                string cachedResult = fromLang == "cs" ? existing.Name_EN : existing.Name_CS;
                bool isEcho = string.Equals(
                    TextNormalizationHelper.NormalizeForComparison(cachedResult),
                    TextNormalizationHelper.NormalizeForComparison(trimmed),
                    StringComparison.Ordinal);

                if (!isEcho)
                {
                    existing.UsageCount++;
                    await SaveAsync(entries);
                    return cachedResult;
                }
                AppLog.WriteWarn(AppErrorCodes.DeepLEcho, "EquipmentTranslation", $"cached entry for '{trimmed}' is an echo, retrying");
            }

            string? translated = await TranslationService.TranslateAsync(trimmed, toLang, fromLang);
            if (string.IsNullOrWhiteSpace(translated)) return name;

            // Skutečné echo z DeepL (nepřeložil, jen vrátil totéž) - neukládat, ať se příště zkusí znovu.
            if (TextNormalizationHelper.NormalizeForComparison(translated) == TextNormalizationHelper.NormalizeForComparison(trimmed))
            {
                AppLog.WriteWarn(AppErrorCodes.DeepLEcho, "EquipmentTranslation", $"DeepL echoed '{trimmed}', not cached");
                return name;
            }

            if (existing != null)
            {
                if (fromLang == "cs") existing.Name_EN = Capitalize(translated);
                else existing.Name_CS = Capitalize(translated);
                existing.UsageCount++;
                await SaveAsync(entries);
                return translated;
            }

            entries.Add(new EquipmentTranslationEntry
            {
                Name_CS = Capitalize(fromLang == "cs" ? trimmed : translated),
                Name_EN = Capitalize(fromLang == "cs" ? translated : trimmed),
                UsageCount = 1
            });

            await SaveAsync(entries);
            return translated;
        }

        public static async Task<List<string>> TranslateEquipmentListAsync(List<string> names, string fromLang, string toLang)
        {
            var result = new List<string>();
            foreach (var name in names)
                result.Add(await TranslateEquipmentNameAsync(name, fromLang, toLang));
            return result;
        }
    }
}
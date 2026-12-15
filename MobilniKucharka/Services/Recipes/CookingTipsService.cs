using MobilniKucharka.Services.Utilities;
using MobilniKucharka.Translation.UI;

namespace MobilniKucharka.Services.Recipes
{
    public sealed record CookingTip(string Text, string Source);

    // Tipy zobrazené pod postupem receptu
    public static class CookingTipsService
    {
        private const string RiceTipCs = "Úspora energie: běžnou rýži (ne basmati ani jasmínovou) nemusíte vařit celou dobu ve varu. Vodu osolte, přidejte rýži, rychle přiveďte k varu, vařič vypněte a hrnec s pokličkou zabalte do utěrek. Potřebná doba bude o trochu delší než při trvalém varu, proto postup nejdřív vyzkoušejte. Na elektrické plotně nechte hrnec po uvedení do varu trochu vychladnout a pak ho zakryjte. Chcete-li rýži podávat hned, propláchněte ji 5 vteřin v cedníku vlažnou vodou a vraťte do hrnce, pak ji obvykle mírně přisolte.";
        private const string RiceTipSourceCs = "Zdroj tipu: Wikikuchařka (Wikibooks), CC BY-SA (upraveno)";

        private static readonly string[] RiceWords = ["RYZE", "RYZI", "RICE"];

        // Jiné druhy rýže a výrobky z rýže; pro ně se tip nezobrazuje
        private static readonly string[] ExcludedPrefixes =
        [
            "BASMATI", "JASM", "ARBORIO", "RIZOT", "RISOTT", "SUSHI", "WILD", "DIVOK",
            "NOODLE", "NUDLE", "VINEGAR", "OCET", "FLOUR", "MOUK", "MILK", "MLEK",
            "PAPER", "PAPIR", "WINE", "VINO", "KRISPIES", "PUDDING", "CAKE", "SYRUP"
        ];

        public static CookingTip? GetTip(IEnumerable<string> ingredientNames) =>
            ingredientNames.Any(IsPlainRice)
                ? new CookingTip(UiTranslator.Tr(RiceTipCs), UiTranslator.Tr(RiceTipSourceCs))
                : null;

        private static bool IsPlainRice(string name)
        {
            string[] tokens = TextNormalizationHelper.NormalizeForComparison(name)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);

            return tokens.Any(t => RiceWords.Contains(t))
                && !tokens.Any(t => ExcludedPrefixes.Any(e => t.StartsWith(e, StringComparison.Ordinal)));
        }
    }
}
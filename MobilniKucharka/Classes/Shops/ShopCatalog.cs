namespace MobilniKucharka.Classes.Shops
{
    public record Shop(string Id, string Name, string Color, string FlyerUrl);

    public static class ShopCatalog
    {
        private const string PrefKey = "EnabledShops";

        public static readonly IReadOnlyList<Shop> All =
        [
            new("kaufland", "Kaufland", "#E10915", "https://prodejny.kaufland.cz/letak.html"),
            new("lidl", "Lidl", "#0050AA", "https://www.lidl.cz/c/akcni-letak/s10008644?srsltid=AY6E962dL5cXkmb3YRbtb_0hKL5MOosw5JEr8G3DEYfSO38HqVTibwzK"),
            new("penny", "Penny", "#CD1719", "https://www.penny.cz/nabidky/letaky"),
            new("globus", "Globus", "#F58220", "https://www.globus.cz/globus/hypermarket/akcni-nabidka"),
            new("billa", "Billa", "#FFD100", "https://www.billa.cz/akcni-letaky"),
            new("tesco", "Tesco", "#00539F", "https://www.itesco.cz/akcni-nabidky/letaky-a-katalogy"),
            new("albert", "Albert", "#00A651", "https://www.albert.cz/aktualni-letaky"),
        ];

        // Výchozí = všechny zapnuté
        public static HashSet<string> GetEnabledIds()
        {
            string raw = Preferences.Default.Get(PrefKey, string.Join(",", All.Select(s => s.Id)));
            return [.. raw.Split(',', StringSplitOptions.RemoveEmptyEntries)];
        }

        public static void SetEnabledIds(IEnumerable<string> ids) =>
            Preferences.Default.Set(PrefKey, string.Join(",", ids));

        public static List<Shop> GetEnabled()
        {
            var ids = GetEnabledIds();
            return [.. All.Where(s => ids.Contains(s.Id))];
        }
    }
}
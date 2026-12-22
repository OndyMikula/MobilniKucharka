using SQLite;

namespace MobilniKucharka.Classes.Shops
{
    // Položka z letáku
    public class FlyerOffer
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        [Indexed]
        public string ShopId { get; set; } = string.Empty;
        public string ShopName { get; set; } = string.Empty;
        public string FlyerId { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string NameKey { get; set; } = string.Empty;
        public string AmountText { get; set; } = string.Empty;

        public double Price { get; set; }
        // Původní cena před slevou, 0 = bez slevy
        public double OriginalPrice { get; set; }

        // Kč za kg/l, 0 = neznámá
        public double UnitPrice { get; set; }
        public DateTime ValidTo { get; set; }
    }

    // Poslední načtený leták obchodu
    public class FlyerState
    {
        [PrimaryKey]
        public string ShopId { get; set; } = string.Empty;
        public string FlyerId { get; set; } = string.Empty;
        public DateTime CheckedUtc { get; set; }
    }

    public class FavouriteOffer
    {
        [PrimaryKey, AutoIncrement]
        public int Id { get; set; }

        public string NameKey { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;

        // "obchod:leták;..." už oznámené
        public string Notified { get; set; } = string.Empty;
    }

    public class FlyerSearchResult
    {
        public FlyerOffer Offer { get; set; } = null!;
        public double Cost { get; set; }
        public bool ByAmount { get; set; }
    }
}
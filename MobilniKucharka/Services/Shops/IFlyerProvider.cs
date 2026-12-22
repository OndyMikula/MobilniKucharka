using MobilniKucharka.Classes.Shops;

namespace MobilniKucharka.Services.Shops
{
    public class FlyerData
    {
        public DateTime ValidTo { get; set; }
        public List<FlyerOffer> Offers { get; set; } = [];
    }

    // Zdroj dat letáků - doplní se, až bude licencovaný zdroj
    public interface IFlyerProvider
    {
        bool IsAvailable { get; }

        // Levný dotaz: ID nejnovějšího letáku
        Task<string?> GetLatestFlyerIdAsync(string shopId, CancellationToken cancellationToken = default);

        // Plná data letáku (časy v UTC)
        Task<FlyerData?> LoadFlyerAsync(string shopId, CancellationToken cancellationToken = default);
    }

    public sealed class NullFlyerProvider : IFlyerProvider
    {
        public bool IsAvailable => false;

        public Task<string?> GetLatestFlyerIdAsync(string shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<FlyerData?> LoadFlyerAsync(string shopId, CancellationToken cancellationToken = default) =>
            Task.FromResult<FlyerData?>(null);
    }

    public static class FlyerProviders
    {
        public static IFlyerProvider Current { get; set; } = new NullFlyerProvider();
    }
}
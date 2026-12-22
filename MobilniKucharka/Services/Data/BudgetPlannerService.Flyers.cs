using MobilniKucharka.Classes.Shops;
using MobilniKucharka.Services.Shops;
using MobilniKucharka.Services.Utilities;

namespace MobilniKucharka.Services.Data
{
    public partial class BudgetPlannerService
    {
        private static readonly TimeSpan FlyerRecheck = TimeSpan.FromHours(6);
        private bool _isFlyersReady;

        private async Task EnsureFlyersReadyAsync()
        {
            await EnsureInitializedAsync();
            if (_isFlyersReady) return;

            await _db.CreateTableAsync<FlyerOffer>();
            await _db.CreateTableAsync<FlyerState>();
            await _db.CreateTableAsync<FavouriteOffer>();
            _isFlyersReady = true;
        }

        public static List<string> GetEnabledShopIds() => [.. ShopCatalog.GetEnabledIds()];

        // Leták se drží v DB, dokud nevyjde nový
        public async Task RefreshFlyersAsync(IEnumerable<string> shopIds, CancellationToken cancellationToken = default)
        {
            var provider = FlyerProviders.Current;
            if (!provider.IsAvailable) return;

            await EnsureFlyersReadyAsync();

            foreach (string shopId in shopIds)
            {
                try
                {
                    var state = await _db.Table<FlyerState>().Where(s => s.ShopId == shopId).FirstOrDefaultAsync();
                    if (state != null && DateTime.UtcNow - state.CheckedUtc < FlyerRecheck) continue;

                    string? latestId = await provider.GetLatestFlyerIdAsync(shopId, cancellationToken);
                    if (string.IsNullOrEmpty(latestId)) continue;

                    if (state != null && state.FlyerId == latestId)
                    {
                        state.CheckedUtc = DateTime.UtcNow;
                        await _db.UpdateAsync(state);
                        continue;
                    }

                    var data = await provider.LoadFlyerAsync(shopId, cancellationToken);
                    if (data == null) continue;

                    foreach (var offer in data.Offers)
                    {
                        offer.Id = 0;
                        offer.ShopId = shopId;
                        offer.FlyerId = latestId;
                        offer.NameKey = TextNormalizationHelper.NormalizeForComparison(offer.Name);
                        if (offer.ValidTo == default) offer.ValidTo = data.ValidTo;
                    }

                    await _db.ExecuteAsync("DELETE FROM FlyerOffer WHERE ShopId = ?", shopId);
                    await _db.InsertAllAsync(data.Offers);
                    await _db.InsertOrReplaceAsync(new FlyerState { ShopId = shopId, FlyerId = latestId, CheckedUtc = DateTime.UtcNow });
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    AppLog.WriteError(AppErrorCodes.FlyerProvider, "Flyers", $"refresh failed: {shopId}", ex);
                }
            }
        }

        // Podle ceny; se zadaným množstvím podle ceny za toto množství
        public async Task<List<FlyerSearchResult>> SearchFlyerOffersAsync(string query, string amountText, IReadOnlyCollection<string> shopIds)
        {
            await EnsureFlyersReadyAsync();

            string[] tokens = TextNormalizationHelper.NormalizeForComparison(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (tokens.Length == 0) return [];

            double grams = string.IsNullOrWhiteSpace(amountText) ? 0 : NutritionEstimationService.ParseAmountToGrams(amountText);
            var now = DateTime.UtcNow;

            var offers = await _db.Table<FlyerOffer>().ToListAsync();

            return [.. offers
                .Where(o => shopIds.Contains(o.ShopId) && o.ValidTo >= now && tokens.All(t => o.NameKey.Contains(t)))
                .Select(o =>
                {
                    bool byAmount = grams > 0 && o.UnitPrice > 0;
                    return new FlyerSearchResult
                    {
                        Offer = o,
                        ByAmount = byAmount,
                        Cost = byAmount ? Math.Round(o.UnitPrice * grams / 1000.0, 2) : o.Price
                    };
                })
                .OrderBy(r => grams > 0 && !r.ByAmount ? 1 : 0)
                .ThenBy(r => r.Cost)];
        }

        public async Task<bool> ToggleFavouriteOfferAsync(string name)
        {
            await EnsureFlyersReadyAsync();

            string key = TextNormalizationHelper.NormalizeForComparison(name);
            if (key.Length == 0) return false;

            var existing = await _db.Table<FavouriteOffer>().Where(f => f.NameKey == key).FirstOrDefaultAsync();
            if (existing != null)
            {
                await _db.DeleteAsync(existing);
                return false;
            }

            await _db.InsertAsync(new FavouriteOffer { NameKey = key, DisplayName = name.Trim() });
            return true;
        }

        public async Task<List<FavouriteOffer>> GetFavouriteOffersAsync()
        {
            await EnsureFlyersReadyAsync();
            var all = await _db.Table<FavouriteOffer>().ToListAsync();
            return [.. all.OrderBy(f => f.DisplayName)];
        }

        // Spouští se při startu appky, bez zdroje dat nedělá nic
        public async Task CheckFavouriteOffersAsync()
        {
            try
            {
                if (!FlyerProviders.Current.IsAvailable) return;

                await EnsureFlyersReadyAsync();
                if (await _db.Table<FavouriteOffer>().CountAsync() == 0) return;

                var shopIds = GetEnabledShopIds();
                await RefreshFlyersAsync(shopIds);

                var matches = await TakeNewFavouriteMatchesAsync(shopIds);
                foreach (var (favourite, offer) in matches.Take(5))
                {
                    FavouriteNotifier.Show(
                        favourite.DisplayName,
                        $"{offer.ShopName}: {offer.Price:0.##} Kč - {offer.Name}",
                        HashCode.Combine(favourite.Id, offer.ShopId, offer.FlyerId));
                }
            }
            catch (Exception ex)
            {
                AppLog.WriteError(AppErrorCodes.FlyerProvider, "Flyers", "favourite check failed", ex);
            }
        }

        // Jedno oznámení na oblíbenou položku, obchod a leták
        private async Task<List<(FavouriteOffer Favourite, FlyerOffer Offer)>> TakeNewFavouriteMatchesAsync(IReadOnlyCollection<string> shopIds)
        {
            var favourites = await _db.Table<FavouriteOffer>().ToListAsync();
            var now = DateTime.UtcNow;
            var offers = (await _db.Table<FlyerOffer>().ToListAsync())
                .Where(o => shopIds.Contains(o.ShopId) && o.ValidTo >= now)
                .ToList();

            var result = new List<(FavouriteOffer, FlyerOffer)>();

            foreach (var favourite in favourites)
            {
                string[] tokens = favourite.NameKey.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var seen = favourite.Notified.Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
                bool changed = false;

                foreach (var offer in offers.Where(o => tokens.All(t => o.NameKey.Contains(t))))
                {
                    string mark = $"{offer.ShopId}:{offer.FlyerId}";
                    if (seen.Contains(mark)) continue;

                    seen.Add(mark);
                    result.Add((favourite, offer));
                    changed = true;
                }

                if (!changed) continue;

                favourite.Notified = string.Join(';', seen.TakeLast(30));
                await _db.UpdateAsync(favourite);
            }

            return result;
        }
    }
}
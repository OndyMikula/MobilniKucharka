using System.Globalization;

namespace MobilniKucharka.Services.Images
{
    public sealed record ImagePickResult(string DisplayPath, string SourcePath, string Crop, bool Reverted);

    public static class ImagePickService
    {
        // Hlavička receptu (detail) a karta složky záložky
        public const double HeaderAspect = 1.5;
        public const double FolderAspect = 1.0;

        // Zhruba tvar fotky v kartě seznamu receptů
        private const double ListCardAspect = 0.86;

        // Celá fotka: rozměr a kvalita
        private const int SourceMaxPx = 1280;
        private const int SourceQuality = 80;

        private static readonly HttpClient _httpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

        private static string NewPath(string prefix) =>
            Path.Combine(FileSystem.AppDataDirectory, $"{prefix}_{Guid.NewGuid():N}.jpg");

        // Nová fotka z galerie: uloží se celá, výřez se jen určí
        public static async Task<ImagePickResult?> PickNewAsync(IDialogService dialogs, double aspect, bool canRevert)
        {
            var results = await MediaPicker.Default.PickPhotosAsync();
            var picked = results.FirstOrDefault();
            if (picked == null) return null;

            string source = NewPath("photo");
            using (Stream stream = await picked.OpenReadAsync())
            {
                await ImageResizeService.SaveResizedAsync(stream, source, SourceMaxPx, SourceQuality);
            }

            var result = await CropAsync(dialogs, source, null, aspect, canRevert);
            if (result == null || result.Reverted) TryDelete(source);
            return result;
        }

        // Úprava ořezu stávajícího obrázku
        public static async Task<ImagePickResult?> EditAsync(IDialogService dialogs, string displayPath, string? sourcePath, string? crop, double aspect, bool canRevert)
        {
            string? source = null;
            string? initial = null;
            bool downloaded = false;

            if (!string.IsNullOrWhiteSpace(sourcePath) && File.Exists(sourcePath))
            {
                source = sourcePath;
                initial = crop;
            }
            else if (!string.IsNullOrWhiteSpace(displayPath) && File.Exists(displayPath))
            {
                source = displayPath;
            }
            else if (displayPath.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                source = await DownloadAsync(displayPath);
                downloaded = true;
            }

            if (source == null) throw new InvalidOperationException("Obrázek se nepodařilo najít.");

            var result = await CropAsync(dialogs, source, initial, aspect, canRevert);
            if (downloaded && (result == null || result.Reverted)) TryDelete(source);
            return result;
        }

        private static async Task<ImagePickResult?> CropAsync(IDialogService dialogs, string source, string? initialCrop, double aspect, bool canRevert)
        {
            double guide = aspect == HeaderAspect ? ListCardAspect : 0;

            var crop = await dialogs.ShowCropAsync(source, aspect, guide, initialCrop, canRevert);
            if (crop == null) return null;
            if (crop.Revert) return new ImagePickResult(string.Empty, string.Empty, string.Empty, true);

            string display = NewPath("crop");
            await ImageResizeService.SaveCroppedAsync(source, display, crop.X, crop.Y, crop.W, crop.H);

            string text = string.Create(CultureInfo.InvariantCulture, $"{crop.X:0.####};{crop.Y:0.####};{crop.W:0.####};{crop.H:0.####}");
            return new ImagePickResult(display, source, text, false);
        }

        private static async Task<string> DownloadAsync(string url)
        {
            string path = NewPath("photo");

            try
            {
                using var response = await LoggedHttp.GetAsync(_httpClient, "ImageDownload", url, AppErrorCodes.ImgRead);
                response.EnsureSuccessStatusCode();

                await using Stream stream = await response.Content.ReadAsStreamAsync();
                await ImageResizeService.SaveResizedAsync(stream, path, SourceMaxPx, SourceQuality);
                return path;
            }
            catch (Exception ex)
            {
                TryDelete(path);
                LoggedHttp.LogUnlessHttp(AppErrorCodes.ImgRead, "ImageDownload", "web image download failed", ex);
                throw new InvalidOperationException("Obrázek se nepodařilo stáhnout. Zkontroluj připojení.", ex);
            }
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex)
            {
                AppLog.WriteWarn(AppErrorCodes.ImgRead, "ImagePick", $"temp delete failed: {ex.GetType().Name}");
            }
        }
    }
}
namespace MobilniKucharka.Services.Images
{
    // Náhled karty v seznamu, velikost podle hustoty displeje
    public static class ThumbnailService
    {
        private const int CardAreaDp = 180;
        private const int JpegQuality = 80;
        private const string ThumbnailSubfolder = "thumbnails";

        private static int TargetPx() =>
            (int)Math.Ceiling(CardAreaDp * Math.Max(1.0, DeviceDisplay.Current.MainDisplayInfo.Density));

        public static async Task<string> GetOrCreateThumbnailAsync(string sourceImagePath)
        {
            if (string.IsNullOrWhiteSpace(sourceImagePath) || !File.Exists(sourceImagePath))
                return sourceImagePath;

            string thumbDir = Path.Combine(FileSystem.CacheDirectory, ThumbnailSubfolder);
            Directory.CreateDirectory(thumbDir);

            int targetPx = TargetPx();
            var sourceInfo = new FileInfo(sourceImagePath);
            string cacheKey = $"{Path.GetFileNameWithoutExtension(sourceImagePath)}_{sourceInfo.LastWriteTimeUtc.Ticks}_{targetPx}.jpg";
            string thumbPath = Path.Combine(thumbDir, cacheKey);

            if (File.Exists(thumbPath))
                return thumbPath;

            try
            {
                using var sourceStream = File.OpenRead(sourceImagePath);
                await ImageResizeService.SaveResizedAsync(sourceStream, thumbPath, targetPx, JpegQuality);
                return thumbPath;
            }
            catch (Exception ex)
            {
                AppLog.WriteError(AppErrorCodes.ImgThumbnail, "Thumbnail", $"thumbnail failed: {Path.GetFileName(sourceImagePath)}", ex);
                return sourceImagePath;
            }
        }
    }
}
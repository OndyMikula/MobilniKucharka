#if ANDROID
using Android.Graphics;
#endif

namespace MobilniKucharka.Services.Images
{
    public static class ImageResizeService
    {
        private const int DefaultMaxDimensionPx = 1080;
        private const int DefaultJpegQuality = 85;

        public static async Task SaveResizedAsync(Stream sourceStream, string destinationPath, int maxDimensionPx = DefaultMaxDimensionPx, int jpegQuality = DefaultJpegQuality)
        {
#if ANDROID
            // Stream z MediaPickeru nemusí jít přetočit, proto se nejdřív načte do paměti
            using var bufferedStream = new MemoryStream();
            await sourceStream.CopyToAsync(bufferedStream);
            bufferedStream.Position = 0;

            await Task.Run(() =>
            {
                var original = BitmapFactory.DecodeStream(bufferedStream);
                if (original == null)
                {
                    bufferedStream.Position = 0;
                    AppLog.WriteWarn(AppErrorCodes.ImgResize, "ImageResize", "decode failed, saved original bytes");
                    using var rawDest = File.Create(destinationPath);
                    bufferedStream.CopyTo(rawDest);
                    return;
                }

                int width = original.Width;
                int height = original.Height;
                double scale = Math.Min(1.0, (double)maxDimensionPx / Math.Max(width, height));

                // Dispose jen jednou, když je resized stejný objekt jako original
                Bitmap resized = scale < 1.0
                    ? Bitmap.CreateScaledBitmap(original, (int)(width * scale), (int)(height * scale), true)!
                    : original;

                try
                {
                    using var destStream = File.Create(destinationPath);
                    resized.Compress(Bitmap.CompressFormat.Jpeg!, jpegQuality, destStream);
                }
                finally
                {
                    if (!ReferenceEquals(resized, original))
                    {
                        resized.Dispose();
                    }
                    original.Dispose();
                }
            });
#else
            using var destStream = File.Create(destinationPath);
            await sourceStream.CopyToAsync(destStream);
#endif
        }

        // Ořez podle zlomků (0-1) původního obrázku
        public static async Task SaveCroppedAsync(string sourcePath, string destinationPath, double x, double y, double width, double height, int maxDimensionPx = DefaultMaxDimensionPx, int jpegQuality = DefaultJpegQuality)
        {
#if ANDROID
            await Task.Run(() =>
            {
                var original = BitmapFactory.DecodeFile(sourcePath);
                if (original == null)
                {
                    AppLog.WriteWarn(AppErrorCodes.ImgResize, "ImageResize", "crop decode failed, saved original file");
                    File.Copy(sourcePath, destinationPath, true);
                    return;
                }

                int px = Math.Clamp((int)Math.Round(x * original.Width), 0, original.Width - 1);
                int py = Math.Clamp((int)Math.Round(y * original.Height), 0, original.Height - 1);
                int pw = Math.Clamp((int)Math.Round(width * original.Width), 1, original.Width - px);
                int ph = Math.Clamp((int)Math.Round(height * original.Height), 1, original.Height - py);

                Bitmap cropped = Bitmap.CreateBitmap(original, px, py, pw, ph)!;
                double scale = Math.Min(1.0, (double)maxDimensionPx / Math.Max(pw, ph));
                Bitmap output = scale < 1.0
                    ? Bitmap.CreateScaledBitmap(cropped, (int)(pw * scale), (int)(ph * scale), true)!
                    : cropped;

                try
                {
                    using var destStream = File.Create(destinationPath);
                    output.Compress(Bitmap.CompressFormat.Jpeg!, jpegQuality, destStream);
                }
                finally
                {
                    if (!ReferenceEquals(output, cropped)) output.Dispose();
                    if (!ReferenceEquals(cropped, original)) cropped.Dispose();
                    original.Dispose();
                }
            });
#else
            await Task.Run(() => File.Copy(sourcePath, destinationPath, true));
#endif
        }
    }
}
using MobilniKucharka.Services;
using System.Security.Cryptography;
using System.Text;

namespace MobilniKucharka.Classes.Recipe.Sharing
{
    // AES-256-GCM, klíč je jen v odkazu (za #), nikdy na GitHubu
    public static class RecipeLinkCrypto
    {
        private const int KeyBytes = 32;
        private const int NonceBytes = 12;
        private const int TagBytes = 16;

        public sealed record Envelope(int Version, string Expires, string Payload);

        public static byte[] NewKey() => RandomNumberGenerator.GetBytes(KeyBytes);

        public static string KeyToText(byte[] key) =>
            Convert.ToBase64String(key).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static bool TryKeyFromText(string text, out byte[] key)
        {
            key = [];
            try
            {
                string base64 = text.Replace('-', '+').Replace('_', '/');
                base64 = base64.PadRight(base64.Length + (4 - base64.Length % 4) % 4, '=');
                key = Convert.FromBase64String(base64);
                return key.Length == KeyBytes;
            }
            catch (FormatException ex)
            {
                AppLog.WriteWarn(AppErrorCodes.ShareCrypto, "RecipeShare", $"invalid key text ({ex.GetType().Name})");
                return false;
            }
        }

        public static Envelope Encrypt(string plaintextJson, byte[] key, string guid, string expires)
        {
            byte[] plaintext = Encoding.UTF8.GetBytes(plaintextJson);
            byte[] nonce = RandomNumberGenerator.GetBytes(NonceBytes);
            byte[] ciphertext = new byte[plaintext.Length];
            byte[] tag = new byte[TagBytes];

            using var aes = new AesGcm(key, TagBytes);
            aes.Encrypt(nonce, plaintext, ciphertext, tag, Aad(guid, expires));

            byte[] blob = [.. nonce, .. tag, .. ciphertext];
            return new Envelope(1, expires, Convert.ToBase64String(blob));
        }

        public static string? TryDecrypt(Envelope envelope, byte[] key, string guid)
        {
            try
            {
                byte[] blob = Convert.FromBase64String(envelope.Payload);
                if (blob.Length < NonceBytes + TagBytes) return null;

                var nonce = blob.AsSpan(0, NonceBytes);
                var tag = blob.AsSpan(NonceBytes, TagBytes);
                var ciphertext = blob.AsSpan(NonceBytes + TagBytes);
                byte[] plaintext = new byte[ciphertext.Length];

                using var aes = new AesGcm(key, TagBytes);
                aes.Decrypt(nonce, ciphertext, tag, plaintext, Aad(guid, envelope.Expires));

                return Encoding.UTF8.GetString(plaintext);
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                AppLog.WriteWarn(AppErrorCodes.ShareCrypto, "RecipeShare", $"decrypt failed ({ex.GetType().Name})");
                return null;
            }
        }

        // Id souboru a expirace jsou součástí ověření, soubor nejde přehodit ani prodloužit
        private static byte[] Aad(string guid, string expires) => Encoding.UTF8.GetBytes($"mk1|{guid}|{expires}");
    }
}
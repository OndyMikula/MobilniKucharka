using System.Text;
using System.Text.Json;

namespace MobilniKucharka.Services.Feedback
{
    public enum FeedbackDispatchResult
    {
        Success,
        NotConfigured,
        NetworkOrApiFailure
    }

    // Odesílá hlášení chyb a nápady na vylepšení tiše na pozadí přes GitHub repository_dispatch,
    // který spustí .github/workflows/send-feedback-email.yml (v samostatném repozitáři
    // MobilniKucharka-Feedback - NE tady, v hlavním kódu aplikace). Repository_dispatch endpoint
    // vyžaduje token se scope "Contents: Read and write" - mnohem širší oprávnění, než mělo dřívější
    // GitHub Discussions řešení (jen "Discussions: write"), takže token míří na prázdný, oddělený
    // repozitář (stejný princip jako MobilniKucharka-SharedRecipes u RecipeLinkShareService) - i po
    // vytažení z APK by šlo poškodit nanejvýš tenhle prázdný repozitář, nikdy skutečný zdrojový kód.
    public class FeedbackDispatchService
    {
        // Sdílená statická instance, ne nová při každém vytvoření služby - viz Copilot review
        // (opakované vytváření HttpClient může vést k vyčerpání socketů/DNS cache).
        private static readonly HttpClient _httpClient = new();
        private static readonly string DispatchUrl = "https://api.github.com/repos/OndyMikula/MobilniKucharka-Feedback/dispatches";

        private const int MaxPayloadChars = 9500;
        private const int MaxLogChars = 6000;

        public static async Task<FeedbackDispatchResult> SendFeedbackAsync(string type, string title, string description, string reproSteps, string appVersion, string language, string userEmail)
        {
            if (string.IsNullOrWhiteSpace(Secrets.FeedbackDispatchToken) ||
                Secrets.FeedbackDispatchToken.Contains("paste_your", StringComparison.OrdinalIgnoreCase))
            {
                AppLog.WriteWarn(AppErrorCodes.FeedbackConfig, "Feedback", "dispatch token not configured");
                return FeedbackDispatchResult.NotConfigured;
            }

            try
            {
                string deviceInfo = DeviceInfoCollector.Collect();
                string logText = await BuildLogTextAsync(type, title, description, reproSteps, appVersion, language, userEmail, deviceInfo);

                var payload = new
                {
                    event_type = "feedback",
                    client_payload = new { type, title, description, reproSteps, appVersion, language, userEmail, deviceInfo, logText }
                };
                string json = JsonSerializer.Serialize(payload);

                // Bez opakování, ať nepřijdou dva e-maily
                using var response = await LoggedHttp.SendAsync(_httpClient, "Feedback", () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Post, DispatchUrl)
                    {
                        Content = new StringContent(json, Encoding.UTF8, "application/vnd.github+json")
                    };
                    request.Headers.Add("Authorization", $"Bearer {Secrets.FeedbackDispatchToken}");
                    request.Headers.Add("User-Agent", "MobilniKucharka-App");
                    request.Headers.Add("Accept", "application/vnd.github+json");
                    return request;
                }, failureCode: AppErrorCodes.FeedbackHttp, retry: false);

                return response.IsSuccessStatusCode ? FeedbackDispatchResult.Success : FeedbackDispatchResult.NetworkOrApiFailure;
            }
            catch (Exception ex)
            {
                LoggedHttp.LogUnlessHttp(AppErrorCodes.FeedbackHttp, "Feedback", "dispatch failed", ex);
                return FeedbackDispatchResult.NetworkOrApiFailure;
            }
        }

        // Nejnovější řádky logu, které se vejdou do zbytku limitu payloadu
        private static async Task<string> BuildLogTextAsync(string type, string title, string description, string reproSteps, string appVersion, string language, string userEmail, string deviceInfo)
        {
            await AppLog.FlushAsync();

            int otherChars = JsonSerializer.Serialize(new { type, title, description, reproSteps, appVersion, language, userEmail, deviceInfo, logText = string.Empty }).Length;
            int allowed = Math.Min(MaxLogChars, MaxPayloadChars - otherChars);
            if (allowed < 200) return string.Empty;

            // Diakritika se v JSON rozšiřuje, proto se délka ověřuje po serializaci
            int ask = allowed;
            string text = AppLog.ReadRecentText(ask);

            while (text.Length > 0 && JsonSerializer.Serialize(text).Length > allowed)
            {
                ask = (int)(ask * 0.85);
                text = AppLog.ReadRecentText(ask);
            }

            return text;
        }
    }
}
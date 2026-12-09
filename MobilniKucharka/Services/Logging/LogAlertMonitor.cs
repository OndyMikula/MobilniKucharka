using System.Diagnostics;

namespace MobilniKucharka.Services
{
    // Sleduje posledních 5 minut HTTP volání, při vysoké chybovosti/latenci zapíše alert
    public static class LogAlertMonitor
    {
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(10);
        private const int MinCalls = 4;
        private const double ErrorRateThreshold = 0.5;
        private const long LatencyThresholdMs = 8000;

        private readonly record struct Sample(DateTime Utc, bool Ok, long LatencyMs);

        private static readonly List<Sample> Samples = [];
        private static readonly Dictionary<string, DateTime> LastAlertUtc = [];
        private static readonly Lock SyncLock = new();

        // Pro banner v dev režimu (kód, zpráva)
        public static event Action<string, string>? AlertRaised;

        public static (string Code, string Message, DateTime Utc)? LastAlert { get; private set; }

        public static void Record(string service, bool ok, long latencyMs)
        {
            string? code = null;
            string? message = null;
            var now = DateTime.UtcNow;

            lock (SyncLock)
            {
                Samples.Add(new Sample(now, ok, latencyMs));
                Samples.RemoveAll(s => now - s.Utc > Window);

                if (Samples.Count >= MinCalls)
                {
                    int failed = Samples.Count(s => !s.Ok);
                    double errorRate = failed / (double)Samples.Count;
                    long p95 = P95(Samples);

                    if (errorRate >= ErrorRateThreshold && CooldownPassed(AppErrorCodes.AlertErrors, now))
                    {
                        code = AppErrorCodes.AlertErrors;
                        message = $"{failed}/{Samples.Count} HTTP calls failed in 5 min (last: {service})";
                    }
                    else if (p95 >= LatencyThresholdMs && CooldownPassed(AppErrorCodes.AlertLatency, now))
                    {
                        code = AppErrorCodes.AlertLatency;
                        message = $"p95 latency {p95} ms over {Samples.Count} calls (last: {service})";
                    }
                }

                if (code != null) LastAlertUtc[code] = now;
            }

            if (code == null || message == null) return;

            LastAlert = (code, message, now);
            AppLog.WriteAlert(code, message);

            try
            {
                AlertRaised?.Invoke(code, message);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[LogAlertMonitor] subscriber failed: {ex.Message}");
            }
        }

        private static bool CooldownPassed(string code, DateTime now) =>
            !LastAlertUtc.TryGetValue(code, out var last) || now - last >= Cooldown;

        private static long P95(List<Sample> samples)
        {
            var sorted = samples.Select(s => s.LatencyMs).Order().ToList();
            int index = Math.Min(sorted.Count - 1, (int)Math.Ceiling(0.95 * sorted.Count) - 1);
            return sorted[index];
        }
    }
}
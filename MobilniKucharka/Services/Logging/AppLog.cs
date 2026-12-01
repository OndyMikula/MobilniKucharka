using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Channels;

namespace MobilniKucharka.Services
{
    public enum AppLogLevel { Debug, Info, Warn, Error, Alert }

    // Položka logu pro developer pruh
    public sealed record LogEntry(DateTime Utc, string Level, string Code, string Service, string Message);

    // Položka pro developer banner
    public sealed record LoggedError(DateTime Utc, string Code, string Service, string Message);

    // Zápis do log.txt na pozadí, nikdy neblokuje UI vlákno
    public static partial class AppLog
    {
        private const long MaxFileBytes = 256 * 1024;
        private const int MaxMessageChars = 300;
        private const int MaxFatalChars = 1500;
        private const string InstallIdKey = "AnonymousInstallId";

        private readonly record struct LogItem(string? Line, TaskCompletionSource? Flush);

        private static readonly Channel<LogItem> LogQueue = Channel.CreateBounded<LogItem>(
            new BoundedChannelOptions(2000) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });

        private static readonly Lock FileLock = new();
        private static readonly AsyncLocal<string?> CurrentScope = new();
        private static string? _installId;
        private static int _writerStarted;

        private const int MaxRecentErrors = 40;
        private static readonly List<LoggedError> RecentErrorBuffer = [];
        private static readonly Lock ErrorLock = new();

        // Pro developer banner: vyvolá se pro každou ERROR/ALERT řádku
        public static event Action? ErrorLogged;

        public static IReadOnlyList<LoggedError> GetRecentErrors()
        {
            lock (ErrorLock) return [.. RecentErrorBuffer];
        }

        public static void ClearRecentErrors()
        {
            lock (ErrorLock) RecentErrorBuffer.Clear();
        }

        public static string GetLogFilePath() => Path.Combine(FileSystem.AppDataDirectory, "log.txt");

        public static string GetPreviousLogFilePath() => Path.Combine(FileSystem.AppDataDirectory, "log.prev.txt");

        public static string NewRequestId() => Guid.NewGuid().ToString("N")[..8];

        // Výchozí reqId pro řádky zapsané uvnitř scope
        public static IDisposable BeginScope(string name)
        {
            string? previous = CurrentScope.Value;
            CurrentScope.Value = $"{name}-{NewRequestId()}";
            return new ScopeToken(() => CurrentScope.Value = previous);
        }

        public static void WriteInfo(string service, string message)
            => Write(AppLogLevel.Info, "-", CurrentScope.Value ?? "-", service, "info", 1, null, null, message);

        public static void WriteDebug(string code, string service, string reqId, string message)
            => Write(AppLogLevel.Debug, code, reqId, service, "debug", 1, null, null, message);

        public static void WriteWarn(string code, string service, string message, string? reqId = null)
            => Write(AppLogLevel.Warn, code, reqId ?? CurrentScope.Value ?? "-", service, "error", 1, null, null, message);

        public static void WriteBefore(string service, string reqId, string message, int attempt = 1)
            => Write(AppLogLevel.Info, "-", reqId, service, "before", attempt, null, null, message);

        public static void WriteAfter(string service, string reqId, string message, int httpStatus, long latencyMs, int attempt = 1)
            => Write(AppLogLevel.Info, "-", reqId, service, "after", attempt, latencyMs, httpStatus, message);

        public static void WriteRetry(string service, string reqId, string message, int attempt, string code)
            => Write(AppLogLevel.Warn, code, reqId, service, "retry", attempt, null, null, message);

        public static void WriteAlert(string code, string message)
            => Write(AppLogLevel.Alert, code, "-", "monitor", "alert", 1, null, null, message);

        public static void WriteError(string code, string service, string message, Exception? exception = null, string? reqId = null, int? httpStatus = null, long? latencyMs = null, int attempt = 1)
        {
            string full = exception == null ? message : $"{message} [{exception.GetType().Name}: {exception.Message}]";
            Write(AppLogLevel.Error, code, reqId ?? CurrentScope.Value ?? "-", service, "error", attempt, latencyMs, httpStatus, full);
        }

        // Pád procesu: zapíše se hned a synchronně, fronta by se nestihla vyprázdnit
        public static void WriteFatal(string code, string service, string message, Exception? exception)
        {
            string full = exception == null ? message : $"{message} [{exception}]";
            Write(AppLogLevel.Error, code, "-", service, "error", 1, null, null, full, MaxFatalChars, immediate: true);
        }

        // Počká, až se fronta zapíše na disk (před čtením/exportem logu)
        public static async Task FlushAsync()
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Enqueue(new LogItem(null, tcs));

            try
            {
                await tcs.Task.WaitAsync(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                Debug.WriteLine("[AppLog] flush timeout");
            }
        }

        // Nejnovější řádky první, v rozsahu maxChars
        public static string ReadRecentText(int maxChars)
        {
            try
            {
                var lines = new List<string>();

                lock (FileLock)
                {
                    string previous = GetPreviousLogFilePath();
                    string current = GetLogFilePath();

                    if (File.Exists(previous)) lines.AddRange(File.ReadLines(previous));
                    if (File.Exists(current)) lines.AddRange(File.ReadLines(current));
                }

                var sb = new StringBuilder();
                for (int i = lines.Count - 1; i >= 0; i--)
                {
                    if (sb.Length + lines[i].Length + 1 > maxChars) break;
                    sb.AppendLine(lines[i]);
                }

                return sb.ToString();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppLog] {AppErrorCodes.LogIo}: {ex.Message}");
                return string.Empty;
            }
        }

        public static async Task<string> ReadRecentTextAsync(int maxChars)
        {

            await FlushAsync();
            return ReadRecentText(maxChars);
        }

        // Nejnovější první, jen WARN/ERROR/ALERT, z log.prev.txt + log.txt
        public static async Task<List<LogEntry>> ReadEntriesAsync(bool includeWarn, int maxEntries, CancellationToken cancellationToken = default)
        {
            await FlushAsync();
            return await Task.Run(() => ParseEntries(includeWarn, maxEntries), cancellationToken);
        }

        private static List<LogEntry> ParseEntries(bool includeWarn, int maxEntries)
        {
            var result = new List<LogEntry>();

            try
            {
                var lines = new List<string>();

                lock (FileLock)
                {
                    string previous = GetPreviousLogFilePath();
                    string current = GetLogFilePath();

                    if (File.Exists(previous)) lines.AddRange(File.ReadLines(previous));
                    if (File.Exists(current)) lines.AddRange(File.ReadLines(current));
                }

                for (int i = lines.Count - 1; i >= 0 && result.Count < maxEntries; i--)
                {
                    string[] parts = lines[i].Split(" | ", 11);
                    if (parts.Length < 11) continue;

                    string level = parts[1];
                    bool wanted = level is "ERROR" or "ALERT" || (includeWarn && level == "WARN");
                    if (!wanted) continue;

                    if (!DateTime.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var utc)) continue;

                    result.Add(new LogEntry(utc, level, parts[2], parts[5], parts[10]));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppLog] {AppErrorCodes.LogIo}: read entries failed: {ex.Message}");
            }

            return result;
        }

        // Kopie celého logu do cache pro přílohu e-mailu (živý soubor se pořád zapisuje)
        public static async Task<string?> CreateSnapshotAsync()
        {
            await FlushAsync();

            try
            {
                var sb = new StringBuilder();

                lock (FileLock)
                {
                    string previous = GetPreviousLogFilePath();
                    string current = GetLogFilePath();

                    if (File.Exists(previous)) sb.Append(File.ReadAllText(previous));
                    if (File.Exists(current)) sb.Append(File.ReadAllText(current));
                }

                if (sb.Length == 0) return null;

                string target = Path.Combine(FileSystem.CacheDirectory, "log.txt");
                await File.WriteAllTextAsync(target, sb.ToString(), Encoding.UTF8);
                return target;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppLog] {AppErrorCodes.LogIo}: snapshot failed: {ex.Message}");
                return null;
            }
        }

        public static void HookGlobalHandlers()
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) =>
                WriteFatal(AppErrorCodes.Unhandled, "App", e.IsTerminating ? "unhandled (terminating)" : "unhandled", e.ExceptionObject as Exception);

            TaskScheduler.UnobservedTaskException += (_, e) =>
            {
                WriteError(AppErrorCodes.TaskUnobserved, "App", "unobserved task exception", e.Exception);
                e.SetObserved();
            };

#if ANDROID
            global::Android.Runtime.AndroidEnvironment.UnhandledExceptionRaiser += (_, e) =>
                WriteFatal(AppErrorCodes.Unhandled, "Android", "unhandled (android)", e.Exception);
#endif
        }

        // Tajné hodnoty v URL/hlavičkách se nikdy nezapisují
        public static string RedactUrl(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;

            string result = SecretQueryRegex().Replace(text, "$1=***");
            return SecretHeaderRegex().Replace(result, "$1 ***");
        }

        [GeneratedRegex(@"(?i)\b(api[_-]?key|auth[_-]?key|app[_-]?key|app[_-]?id|x-app-key|key|token|password|pwd|secret|k)=([^&\s""']+)")]
        private static partial Regex SecretQueryRegex();

        [GeneratedRegex(@"(?i)\b(Bearer|DeepL-Auth-Key|Basic)\s+[A-Za-z0-9._\-:+/=]+")]
        private static partial Regex SecretHeaderRegex();

        private static void Write(AppLogLevel level, string code, string reqId, string service, string phase, int attempt, long? latencyMs, int? httpStatus, string message, int maxChars = MaxMessageChars, bool immediate = false)
        {
            string line = string.Join(" | ",
                DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
                LevelText(level),
                code,
                reqId,
                GetInstallId(),
                service,
                phase,
                attempt.ToString(CultureInfo.InvariantCulture),
                latencyMs?.ToString(CultureInfo.InvariantCulture) ?? "-",
                httpStatus?.ToString(CultureInfo.InvariantCulture) ?? "-",
                Sanitize(message, maxChars));

            Debug.WriteLine(line);

            // Debug řádky jdou jen do Output okna
            if (level == AppLogLevel.Debug) return;

            if (level is AppLogLevel.Error or AppLogLevel.Alert) NotifyError(code, service, message);

            if (immediate)
                WriteBatch(line + Environment.NewLine);
            else
                Enqueue(new LogItem(line, null));
        }

        private static void NotifyError(string code, string service, string message)
        {
            lock (ErrorLock)
            {
                RecentErrorBuffer.Add(new LoggedError(DateTime.UtcNow, code, service, Sanitize(message, MaxMessageChars)));
                if (RecentErrorBuffer.Count > MaxRecentErrors) RecentErrorBuffer.RemoveAt(0);
            }

            try
            {
                ErrorLogged?.Invoke();
            }
            catch (Exception ex)
            {
                // Chyba odběratele se nikdy nelogguje znovu (smyčka)
                Debug.WriteLine($"[AppLog] error subscriber failed: {ex.Message}");
            }
        }

        private static string Sanitize(string? message, int maxChars)
        {
            if (string.IsNullOrEmpty(message)) return string.Empty;

            string cleaned = RedactUrl(message).Replace("\r", " ").Replace("\n", " ").Replace("|", "/");
            return cleaned.Length > maxChars ? cleaned[..maxChars] + "..." : cleaned;
        }

        private static string LevelText(AppLogLevel level) => level switch
        {
            AppLogLevel.Debug => "DEBUG",
            AppLogLevel.Info => "INFO",
            AppLogLevel.Warn => "WARN",
            AppLogLevel.Error => "ERROR",
            _ => "ALERT"
        };

        // Anonymní ID instalace, žádné ID hardwaru
        private static string GetInstallId()
        {
            if (_installId != null) return _installId;

            try
            {
                string stored = Preferences.Default.Get(InstallIdKey, string.Empty);
                if (string.IsNullOrEmpty(stored))
                {
                    stored = Guid.NewGuid().ToString("N")[..12];
                    Preferences.Default.Set(InstallIdKey, stored);
                }

                _installId = stored;
                return stored;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppLog] install id unavailable: {ex.Message}");
                return "unknown";
            }
        }

        private static void Enqueue(LogItem item)
        {
            if (Interlocked.CompareExchange(ref _writerStarted, 1, 0) == 0)
                _ = Task.Run(WriterLoopAsync);

            LogQueue.Writer.TryWrite(item);
        }

        private static async Task WriterLoopAsync()
        {
            var reader = LogQueue.Reader;
            var batch = new StringBuilder();
            var flushes = new List<TaskCompletionSource>();

            try
            {
                while (await reader.WaitToReadAsync().ConfigureAwait(false))
                {
                    while (reader.TryRead(out var item))
                    {
                        if (item.Line != null) batch.AppendLine(item.Line);
                        if (item.Flush != null) flushes.Add(item.Flush);
                    }

                    WriteBatch(batch.ToString());
                    batch.Clear();

                    foreach (var flush in flushes) flush.TrySetResult();
                    flushes.Clear();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppLog] writer stopped: {ex.Message}");
            }
        }

        // Chyba zápisu logu se nikdy nelogguje znovu do souboru, jen do Debug
        private static void WriteBatch(string text)
        {
            if (text.Length == 0) return;

            try
            {
                lock (FileLock)
                {
                    string path = GetLogFilePath();
                    RotateIfNeeded(path);
                    File.AppendAllText(path, text, Encoding.UTF8);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[AppLog] {AppErrorCodes.LogIo}: {ex.Message}");
            }
        }

        private static void RotateIfNeeded(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < MaxFileBytes) return;

            string previous = GetPreviousLogFilePath();
            if (File.Exists(previous)) File.Delete(previous);
            File.Move(path, previous);
        }

        private sealed class ScopeToken(Action onDispose) : IDisposable
        {
            public void Dispose() => onDispose();
        }
    }
}
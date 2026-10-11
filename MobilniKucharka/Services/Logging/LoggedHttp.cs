using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace MobilniKucharka.Services
{
    // Obálka nad HttpClient: log před/po, jeden opakovaný pokus u přechodných chyb.
    // Výjimky se po zalogování vždy znovu vyhodí, volající kód zůstává stejný.
    public static class LoggedHttp
    {
        private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(500);
        private const string LoggedMarker = "mk.logged";

        public static Task<HttpResponseMessage> GetAsync(HttpClient client, string service, string url, string? failureCode = null, bool retry = true, CancellationToken cancellationToken = default)
            => SendAsync(client, service, () => new HttpRequestMessage(HttpMethod.Get, url), failureCode, retry, cancellationToken);

        public static Task<HttpResponseMessage> PostAsync(HttpClient client, string service, string url, Func<HttpContent> createContent, string? failureCode = null, bool retry = true, CancellationToken cancellationToken = default)
            => SendAsync(client, service, () => new HttpRequestMessage(HttpMethod.Post, url) { Content = createContent() }, failureCode, retry, cancellationToken);

        // createRequest se volá při každém pokusu (HttpRequestMessage nejde poslat dvakrát)
        public static async Task<HttpResponseMessage> SendAsync(HttpClient client, string service, Func<HttpRequestMessage> createRequest, string? failureCode = null, bool retry = true, CancellationToken cancellationToken = default)
        {
            string reqId = AppLog.NewRequestId();
            int maxAttempts = retry ? 2 : 1;

            for (int attempt = 1; ; attempt++)
            {
                using var request = createRequest();
                string target = $"{request.Method} {AppLog.RedactUrl(request.RequestUri?.ToString() ?? string.Empty)}";

                AppLog.WriteBefore(service, reqId, target, attempt);
                var stopwatch = Stopwatch.StartNew();

                try
                {
                    var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
                    stopwatch.Stop();

                    int status = (int)response.StatusCode;
                    bool success = response.IsSuccessStatusCode;

                    LogAlertMonitor.Record(service, success, stopwatch.ElapsedMilliseconds);
                    AppLog.WriteAfter(service, reqId, target, status, stopwatch.ElapsedMilliseconds, attempt);

                    if (success) return response;

                    string code = failureCode ?? StatusCode(status);

                    if ((status == 429 || status >= 500) && attempt < maxAttempts)
                    {
                        response.Dispose();
                        AppLog.WriteRetry(service, reqId, $"HTTP {status}", attempt, code);
                        await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    AppLog.WriteError(code, service, $"HTTP {status} {target}", null, reqId, status, stopwatch.ElapsedMilliseconds, attempt);
                    return response;
                }
                catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
                {
                    // Záměrné zrušení uživatelem, jen Debug
                    AppLog.WriteDebug(AppErrorCodes.NetCancelled, service, reqId, target);
                    MarkLogged(ex);
                    throw;
                }
                catch (OperationCanceledException ex)
                {
                    stopwatch.Stop();
                    LogAlertMonitor.Record(service, false, stopwatch.ElapsedMilliseconds);

                    if (attempt < maxAttempts && !IsOffline())
                    {
                        AppLog.WriteRetry(service, reqId, "timeout", attempt, AppErrorCodes.NetTimeout);
                        await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    AppLog.WriteError(AppErrorCodes.NetTimeout, service, $"timeout {target}", ex, reqId, null, stopwatch.ElapsedMilliseconds, attempt);
                    MarkLogged(ex);
                    throw;
                }
                catch (Exception ex) when (ex is HttpRequestException or WebException or IOException)
                {
                    stopwatch.Stop();
                    LogAlertMonitor.Record(service, false, stopwatch.ElapsedMilliseconds);

                    string code = IsUnreachable(ex) ? AppErrorCodes.NetUnreachable : AppErrorCodes.NetException;

                    // Bez sítě se opakování nevyplatí
                    if (attempt < maxAttempts && !IsOffline())
                    {
                        AppLog.WriteRetry(service, reqId, ex.GetType().Name, attempt, code);
                        await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                        continue;
                    }

                    AppLog.WriteError(code, service, target, ex, reqId, null, stopwatch.ElapsedMilliseconds, attempt);
                    MarkLogged(ex);
                    throw;
                }
                catch (Exception ex)
                {
                    stopwatch.Stop();
                    LogAlertMonitor.Record(service, false, stopwatch.ElapsedMilliseconds);
                    AppLog.WriteError(AppErrorCodes.NetException, service, $"unexpected {target}", ex, reqId, null, stopwatch.ElapsedMilliseconds, attempt);
                    MarkLogged(ex);
                    throw;
                }
            }
        }

        // Přečte tělo a zapíše MK-HTTP-0, když je prázdné
        public static async Task<string> ReadStringAsync(HttpResponseMessage response, string service, CancellationToken cancellationToken = default)
        {
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(body))
                AppLog.WriteWarn(AppErrorCodes.HttpEmptyBody, service, $"empty body (HTTP {(int)response.StatusCode})");

            return body;
        }

        // Tělo musí být JSON objekt/pole, jinak MK-HTTP-0 a null
        public static async Task<string?> ReadJsonAsync(HttpResponseMessage response, string service, CancellationToken cancellationToken = default)
        {
            string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            string trimmed = body.TrimStart();

            if (trimmed.StartsWith('{') || trimmed.StartsWith('[')) return body;

            AppLog.WriteWarn(AppErrorCodes.HttpEmptyBody, service, $"empty or non-JSON body (HTTP {(int)response.StatusCode})");
            return null;
        }

        // Chyby, které už zalogoval SendAsync, se podruhé nezapisují
        public static void LogUnlessHttp(string code, string service, string message, Exception ex)
        {
            if (ex is OperationCanceledException || ex.Data.Contains(LoggedMarker)) return;

            AppLog.WriteError(code, service, message, ex);
        }

        private static void MarkLogged(Exception ex)
        {
            ex.Data[LoggedMarker] = true;
        }

        // Android hlásí chybějící síť různými typy výjimek, proto se prochází celý řetěz
        private static bool IsUnreachable(Exception ex)
        {
            for (var current = ex; current != null; current = current.InnerException)
            {
                if (current is HttpRequestException { HttpRequestError: HttpRequestError.NameResolutionError or HttpRequestError.ConnectionError }) return true;
                if (current is SocketException) return true;
                if (current is WebException { Status: WebExceptionStatus.NameResolutionFailure or WebExceptionStatus.ConnectFailure }) return true;

                string message = current.Message;
                if (message.Contains("Unable to resolve host", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("Connection failure", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("Network is unreachable", StringComparison.OrdinalIgnoreCase) ||
                    message.Contains("No address associated", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private static bool IsOffline()
        {
            try
            {
                return Connectivity.Current.NetworkAccess == NetworkAccess.None;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[LoggedHttp] connectivity check failed: {ex.Message}");
                return false;
            }
        }

        private static string StatusCode(int status) =>
            status == 429 ? AppErrorCodes.Http429 : status >= 500 ? AppErrorCodes.Http5xx : AppErrorCodes.Http4xx;
    }
}
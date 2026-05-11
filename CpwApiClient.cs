using System;
using System.Configuration;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CPW.MainInstaller
{
    internal sealed class CpwApiClient
    {
        private static readonly HttpClient Http = new HttpClient();

        public bool IsEnabled()
        {
            string raw = ConfigurationManager.AppSettings["EnableCpwApiSync"] ?? "false";
            return raw.Trim().Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        public string GetBaseUrl()
        {
            // Observação: a raiz deve ser só host+porta. Ex.: http://127.0.0.1:8000 (sem /docs)
            string v = (ConfigurationManager.AppSettings["ApiBaseUrl"] ?? "http://127.0.0.1:8000").Trim();
            if (v.EndsWith("/docs", StringComparison.OrdinalIgnoreCase))
                v = v.Substring(0, v.Length - 5);
            return v.TrimEnd('/');
        }

        public string GetPrefix()
        {
            string p = (ConfigurationManager.AppSettings["ApiPrefix"] ?? "/cpw/v1").Trim();
            if (!p.StartsWith("/")) p = "/" + p;
            return p.TrimEnd('/');
        }

        public string GetApiKey()
        {
            return (ConfigurationManager.AppSettings["ApiKey"] ?? "").Trim();
        }

        public int GetRefreshSeconds()
        {
            string raw = (ConfigurationManager.AppSettings["ApiRefreshSeconds"] ?? "3").Trim();
            if (int.TryParse(raw, out int v) && v > 0 && v <= 60) return v;
            return 3;
        }

        public async Task<string> GetAsync(string relativePath, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, BuildUrl(relativePath));
            AddHeaders(req);
            using (HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
            {
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException($"HTTP {(int)resp.StatusCode} - {resp.ReasonPhrase}\r\n{body}");
                }
                return body;
            }
        }

        public async Task<string> PostJsonAsync(string relativePath, string jsonBody, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, BuildUrl(relativePath));
            AddHeaders(req);
            req.Content = new StringContent(jsonBody ?? "{}", Encoding.UTF8, "application/json");
            using (HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
            {
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException($"HTTP {(int)resp.StatusCode} - {resp.ReasonPhrase}\r\n{body}");
                }
                return body;
            }
        }

        public async Task<string> PutJsonAsync(string relativePath, string jsonBody, CancellationToken ct)
        {
            var req = new HttpRequestMessage(HttpMethod.Put, BuildUrl(relativePath));
            AddHeaders(req);
            req.Content = new StringContent(jsonBody ?? "{}", Encoding.UTF8, "application/json");
            using (HttpResponseMessage resp = await Http.SendAsync(req, ct).ConfigureAwait(false))
            {
                string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                if (!resp.IsSuccessStatusCode)
                {
                    throw new InvalidOperationException($"HTTP {(int)resp.StatusCode} - {resp.ReasonPhrase}\r\n{body}");
                }
                return body;
            }
        }

        private string BuildUrl(string relativePath)
        {
            string p = (relativePath ?? "").Trim();
            if (!p.StartsWith("/")) p = "/" + p;
            return GetBaseUrl() + p;
        }

        private void AddHeaders(HttpRequestMessage req)
        {
            string apiKey = GetApiKey();
            if (!string.IsNullOrWhiteSpace(apiKey))
            {
                req.Headers.TryAddWithoutValidation("X-API-Key", apiKey);
            }
        }
    }
}


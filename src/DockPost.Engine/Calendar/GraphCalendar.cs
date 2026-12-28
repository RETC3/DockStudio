using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace DockPost.Engine.Calendars
{
    /// <summary>Microsoft chiede di aspettare prima di riprovare.</summary>
    public sealed class GraphBusyException : Exception
    {
        public GraphBusyException(TimeSpan wait, bool everything) : base("Microsoft Graph: busy") => (Wait, Everything) = (wait, everything);
        public TimeSpan Wait { get; }
        /// <summary>Vale per tutto l'account; altrimenti è un errore su una sola richiesta.</summary>
        public bool Everything { get; }
    }

    /// <summary>Le richieste a Microsoft Graph per i calendari di un account.</summary>
    internal sealed class GraphCalendar
    {
        private const string Root = "https://graph.microsoft.com/v1.0/";
        private static readonly HttpClient Shared = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(100) };
        private readonly HttpClient _http;
        private readonly Func<CancellationToken, Task<string>> _token;

        public GraphCalendar(Func<CancellationToken, Task<string>> token, HttpMessageHandler? handler = null)
        {
            _token = token;
            _http = handler == null ? Shared : new HttpClient(handler);
        }

        public static string Id(string id) => Uri.EscapeDataString(id);

        /// <summary>Una richiesta; null con 404 (o 410 letto da chi chiama con <see cref="GraphException"/>).</summary>
        public async Task<JsonElement?> SendAsync(HttpMethod method, string path, JsonObject? body, CancellationToken cancel)
        {
            var uri = new Uri(path.StartsWith("https://", StringComparison.Ordinal) ? path : Root + path);
            // gli indirizzi delle pagine arrivano dal server: il token va solo a Microsoft Graph
            if (uri.Scheme != Uri.UriSchemeHttps || uri.Host != GraphMail.Host) throw new GraphException(HttpStatusCode.BadGateway, "BadAddress", "Unexpected address.");
            using var request = new HttpRequestMessage(method, uri);
            request.Headers.Authorization = new("Bearer", await _token(cancel).ConfigureAwait(false));
            request.Headers.TryAddWithoutValidation("Prefer", "outlook.timezone=\"UTC\", outlook.body-content-type=\"text\", odata.maxpagesize=200");
            if (body != null) request.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await _http.SendAsync(request, cancel).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.NotFound) return null;
            var text = await response.Content.ReadAsStringAsync(cancel).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                if (string.IsNullOrWhiteSpace(text)) return default(JsonElement);
                using var json = JsonDocument.Parse(text);
                return json.RootElement.Clone();
            }
            if (response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout or HttpStatusCode.BadGateway or HttpStatusCode.InternalServerError)
            {
                var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1);
                throw new GraphBusyException(wait > TimeSpan.FromMinutes(30) ? TimeSpan.FromMinutes(30) : wait, response.StatusCode != HttpStatusCode.InternalServerError);
            }
            string code = "", message = "";
            try
            {
                using var json = JsonDocument.Parse(text);
                code = GraphEvents.Str(json.RootElement, "error", "code") ?? "";
                message = GraphEvents.Str(json.RootElement, "error", "message") ?? "";
            }
            catch (JsonException) { }
            throw new GraphException(response.StatusCode, code, message);
        }

        public Task<JsonElement?> GetAsync(string path, CancellationToken cancel) => SendAsync(HttpMethod.Get, path, null, cancel);

        /// <summary>Tutte le pagine di un elenco, e il collegamento per le prossime differenze se c'è.</summary>
        public async Task<(List<JsonElement> Items, string? DeltaLink)> ListAsync(string path, CancellationToken cancel)
        {
            var items = new List<JsonElement>();
            var seen = new HashSet<string>();
            for (string? next = path; next != null;)
            {
                // Microsoft a volte restituisce la stessa pagina all'infinito
                if (!seen.Add(next) || seen.Count > 2000) throw new GraphException(HttpStatusCode.BadGateway, "PageLoop", "The same page was returned twice.");
                if (await GetAsync(next, cancel).ConfigureAwait(false) is not { ValueKind: JsonValueKind.Object } page) throw new GraphException(HttpStatusCode.NotFound, "NotFound", "The list is not available.");
                if (page.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.Array) items.AddRange(value.EnumerateArray());
                next = GraphEvents.Str(page, "@odata.nextLink");
                if (GraphEvents.Str(page, "@odata.deltaLink") is { } delta) return (items, delta);
            }
            return (items, null);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using MimeKit;

namespace DockPost.Engine
{
    /// <summary>Errore di Microsoft Graph con il codice HTTP e il testo di Microsoft.</summary>
    public sealed class GraphException : Exception
    {
        public GraphException(HttpStatusCode status, string code, string message) : base($"{(int)status} {code}: {message}")
        {
            Status = status;
            Code = code;
        }

        public HttpStatusCode Status { get; }
        public string Code { get; }

        /// <summary>Accesso scaduto o permesso di invio mancante: si risolve rientrando con Microsoft.</summary>
        public bool NeedsSignIn => Status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;
    }

    /// <summary>
    /// Invio della posta con Microsoft Graph per gli account Microsoft: il messaggio parte così com'è (MIME, con le
    /// intestazioni di risposta, la priorità, la conferma di lettura e i destinatari nascosti) e Graph ne salva la copia
    /// in Posta inviata. Fino a circa 3 MB con una sola richiesta; più grande, prima una bozza senza allegati, poi gli
    /// allegati (quelli grossi a pezzi, fino a 150 MB l'uno) e infine l'invio della bozza.
    /// </summary>
    public static class GraphMail
    {
        public const string Host = "graph.microsoft.com";
        private const string Me = "https://graph.microsoft.com/v1.0/me";

        /// <summary>Messaggio MIME più grande di così: si passa dalla bozza (Graph accetta richieste fino a 4 MB, in base64).</summary>
        public const int DirectLimit = 3 * 1024 * 1024;

        /// <summary>Allegati sotto questa misura si aggiungono con una richiesta sola; sopra, con una sessione di caricamento.</summary>
        private const int SmallAttachment = 3 * 1024 * 1024;

        /// <summary>Pezzi della sessione di caricamento: multipli di 320 KiB, come chiede Microsoft.</summary>
        private const int Chunk = 10 * 320 * 1024;

        public const long MaxAttachment = 150L * 1024 * 1024;

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };

        /// <param name="me">Indirizzo di Graph per l'utente (solo i controlli automatici ne usano uno finto, in locale).</param>
        public static async Task SendAsync(MimeMessage message, Func<CancellationToken, Task<string>> token, CancellationToken cancel, string? me = null)
        {
            var Me = me ?? GraphMail.Me;
            var mime = ToBytes(message);
            if (mime.Length <= DirectLimit)
            {
                await Send(HttpMethod.Post, Me + "/sendMail", await token(cancel), MimeContent(mime), cancel);
                return;
            }

            var (light, attachments) = SplitAttachments(message);
            var lightBytes = ToBytes(light);
            if (lightBytes.Length > DirectLimit)
                throw new GraphException(HttpStatusCode.RequestEntityTooLarge, "MessageTooLarge", "The message text and its pictures are larger than 3 MB.");
            var tooBig = attachments.FirstOrDefault(a => a.Data.Length > MaxAttachment);
            if (tooBig != null)
                throw new GraphException(HttpStatusCode.RequestEntityTooLarge, "AttachmentTooLarge", $"{tooBig.Name} is larger than 150 MB.");

            using var created = await Send(HttpMethod.Post, Me + "/messages", await token(cancel), MimeContent(lightBytes), cancel);
            var id = JsonDocument.Parse(await created.Content.ReadAsStringAsync(cancel)).RootElement.GetProperty("id").GetString()
                     ?? throw new GraphException(HttpStatusCode.BadGateway, "NoId", "Microsoft did not return the draft id.");
            var draft = Me + "/messages/" + Uri.EscapeDataString(id);
            try
            {
                foreach (var a in attachments)
                {
                    if (a.Data.Length < SmallAttachment) await AddSmall(draft, a, await token(cancel), cancel);
                    else await Upload(draft, a, await token(cancel), cancel, allowHttp: me != null);
                }
                using var _ = await Send(HttpMethod.Post, draft + "/send", await token(cancel), null, cancel);
            }
            catch
            {
                // non partito: la bozza a metà non deve restare tra le Bozze dell'utente
                try { using var _ = await Send(HttpMethod.Delete, draft, await token(CancellationToken.None), null, CancellationToken.None); } catch { }
                throw;
            }
        }

        private sealed record Attachment(string Name, string ContentType, string? ContentId, bool Inline, byte[] Data);

        private static byte[] ToBytes(MimeMessage message)
        {
            using var ms = new MemoryStream();
            message.WriteTo(FormatOptions.Default, ms);
            return ms.ToArray();
        }

        private static HttpContent MimeContent(byte[] mime) =>
            new StringContent(Convert.ToBase64String(mime), Encoding.ASCII, "text/plain");

        /// <summary>Copia del messaggio senza gli allegati (che si aggiungono dopo alla bozza), più gli allegati tolti.</summary>
        private static (MimeMessage Light, List<Attachment> Attachments) SplitAttachments(MimeMessage message)
        {
            using var ms = new MemoryStream(ToBytes(message));
            var light = MimeMessage.Load(ms);
            var removed = new List<Attachment>();
            void Strip(Multipart multipart)
            {
                for (int i = multipart.Count - 1; i >= 0; i--)
                {
                    switch (multipart[i])
                    {
                        case MimePart part when part.IsAttachment:
                            using (var data = new MemoryStream())
                            {
                                part.Content?.DecodeTo(data);
                                removed.Add(new Attachment(part.FileName ?? "allegato", part.ContentType.MimeType, null, false, data.ToArray()));
                            }
                            multipart.RemoveAt(i);
                            break;
                        case Multipart inner:
                            Strip(inner);
                            break;
                    }
                }
            }
            if (light.Body is Multipart root) Strip(root);
            removed.Reverse();
            return (light, removed);
        }

        private static async Task AddSmall(string draft, Attachment a, string token, CancellationToken cancel)
        {
            var json = JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["@odata.type"] = "#microsoft.graph.fileAttachment",
                ["name"] = a.Name,
                ["contentType"] = a.ContentType,
                ["contentBytes"] = Convert.ToBase64String(a.Data),
            });
            using var _ = await Send(HttpMethod.Post, draft + "/attachments", token,
                new StringContent(json, Encoding.UTF8, "application/json"), cancel);
        }

        /// <summary>Allegato grande: sessione di caricamento, poi i pezzi (senza il token: l'indirizzo è già autorizzato).</summary>
        private static async Task Upload(string draft, Attachment a, string token, CancellationToken cancel, bool allowHttp)
        {
            var json = JsonSerializer.Serialize(new
            {
                AttachmentItem = new { attachmentType = "file", name = a.Name, size = a.Data.LongLength, contentType = a.ContentType },
            });
            using var session = await Send(HttpMethod.Post, draft + "/attachments/createUploadSession", token,
                new StringContent(json, Encoding.UTF8, "application/json"), cancel);
            var url = JsonDocument.Parse(await session.Content.ReadAsStringAsync(cancel)).RootElement.GetProperty("uploadUrl").GetString()
                      ?? throw new GraphException(HttpStatusCode.BadGateway, "NoUploadUrl", "Microsoft did not return the upload address.");
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) && !(allowHttp && url.StartsWith("http://127.0.0.1", StringComparison.Ordinal)))
                throw new GraphException(HttpStatusCode.BadGateway, "BadUploadUrl", "Unexpected upload address.");
            long total = a.Data.LongLength;
            for (long start = 0; start < total; start += Chunk)
            {
                int length = (int)Math.Min(Chunk, total - start);
                using var piece = new ByteArrayContent(a.Data, (int)start, length);
                piece.Headers.ContentRange = new ContentRangeHeaderValue(start, start + length - 1, total);
                piece.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                using var request = new HttpRequestMessage(HttpMethod.Put, url) { Content = piece };
                using var response = await Http.SendAsync(request, cancel);
                if (!response.IsSuccessStatusCode) throw await Failure(response, cancel);
            }
        }

        private static async Task<HttpResponseMessage> Send(HttpMethod method, string url, string token, HttpContent? content, CancellationToken cancel)
        {
            using var request = new HttpRequestMessage(method, url) { Content = content };
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await Http.SendAsync(request, cancel);
            if (response.IsSuccessStatusCode) return response;
            using (response) throw await Failure(response, cancel);
        }

        private static async Task<GraphException> Failure(HttpResponseMessage response, CancellationToken cancel)
        {
            string code = response.StatusCode.ToString(), text = response.ReasonPhrase ?? "";
            try
            {
                var body = await response.Content.ReadAsStringAsync(cancel);
                if (body.Length > 0 && JsonDocument.Parse(body).RootElement.TryGetProperty("error", out var error))
                {
                    if (error.TryGetProperty("code", out var c) && c.GetString() is { } cs) code = cs;
                    if (error.TryGetProperty("message", out var m) && m.GetString() is { } ms) text = ms;
                }
            }
            catch (JsonException) { }
            return new GraphException(response.StatusCode, code, text);
        }
    }
}

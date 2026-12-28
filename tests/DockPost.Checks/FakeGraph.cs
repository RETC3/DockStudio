using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace DockPost.Checks
{
    /// <summary>Un finto Microsoft Graph in memoria: calendari, viste, differenze, serie, risposte agli inviti.</summary>
    internal sealed class FakeGraph : HttpMessageHandler
    {
        private static readonly CultureInfo C = CultureInfo.InvariantCulture;

        internal sealed class Ev
        {
            public string Id = "", Calendar = "";
            public JsonObject Json = new();
            public Dictionary<DateTime, JsonObject> Changed = new();
            public HashSet<DateTime> Deleted = new();
            public int Version;
        }

        public readonly List<JsonObject> Calendars = new();
        public readonly Dictionary<string, Ev> Events = new();
        public readonly List<string> Log = new();
        private readonly Dictionary<string, int> _removed = new();
        private int _version = 1, _next = 1;

        /// <summary>Se dà una risposta, la richiesta non arriva al server.</summary>
        public Func<HttpRequestMessage, HttpResponseMessage?>? Before;
        /// <summary>Il server esegue ma la risposta si perde (una volta).</summary>
        public bool LoseNextPost;
        /// <summary>Pagine piccole, per provare i collegamenti alla pagina dopo.</summary>
        public int PageSize = 3;

        public FakeGraph()
        {
            Calendars.Add(new JsonObject { ["id"] = "main", ["name"] = "Calendario", ["color"] = "auto", ["hexColor"] = "", ["isDefaultCalendar"] = true, ["canEdit"] = true });
            Calendars.Add(new JsonObject { ["id"] = "side", ["name"] = "Turni", ["color"] = "lightGreen", ["hexColor"] = "", ["isDefaultCalendar"] = false, ["canEdit"] = true });
            Calendars.Add(new JsonObject { ["id"] = "hol", ["name"] = "Festività", ["color"] = "lightRed", ["isDefaultCalendar"] = false, ["canEdit"] = false });
            Calendars.Add(new JsonObject { ["id"] = "anna", ["name"] = "Anna Verdi", ["color"] = "auto", ["isDefaultCalendar"] = false, ["canEdit"] = false, ["isSharedWithMe"] = true });
        }

        public int Count(string start) => Log.Count(l => l.StartsWith(start, StringComparison.Ordinal));

        /// <summary>Un appuntamento messo da Outlook (ora di Roma).</summary>
        public Ev Add(string title, DateTime start, DateTime end, string calendar = "main", JsonObject? recurrence = null, Action<JsonObject>? more = null)
        {
            var json = new JsonObject
            {
                ["subject"] = title, ["start"] = When(start), ["end"] = When(end), ["isAllDay"] = false, ["showAs"] = "busy", ["isReminderOn"] = true, ["reminderMinutesBeforeStart"] = 15,
                ["body"] = new JsonObject { ["contentType"] = "text", ["content"] = "" }, ["location"] = new JsonObject { ["displayName"] = "" }, ["isOrganizer"] = true,
            };
            if (recurrence != null) json["recurrence"] = recurrence;
            more?.Invoke(json);
            return Put(calendar, json);
        }

        public static JsonObject When(DateTime d) => new() { ["dateTime"] = d.ToString("s", C), ["timeZone"] = "W. Europe Standard Time" };

        public static JsonObject Weekly(DateTime start, int? count = null, params string[] days) => new()
        {
            ["pattern"] = new JsonObject { ["type"] = "weekly", ["interval"] = 1, ["daysOfWeek"] = new JsonArray(days.Select(d => (JsonNode)d).ToArray()), ["firstDayOfWeek"] = "monday" },
            ["range"] = new JsonObject { ["type"] = count == null ? "noEnd" : "numbered", ["startDate"] = start.ToString("yyyy-MM-dd", C), ["numberOfOccurrences"] = count ?? 0, ["recurrenceTimeZone"] = "W. Europe Standard Time" },
        };

        private Ev Put(string calendar, JsonObject json)
        {
            var e = new Ev { Id = "ev" + _next++, Calendar = calendar, Json = json, Version = ++_version };
            json["iCalUId"] ??= "ical-" + e.Id;
            Events[e.Id] = e;
            return e;
        }

        public void Touch(Ev e, Action<JsonObject> change) { change(e.Json); e.Version = ++_version; }
        public void Remove(string id) { Events.Remove(id); _removed[id] = ++_version; }
        /// <summary>Una modifica di una volta sola; null la toglie.</summary>
        public void TouchOne(Ev e, DateTime originalUtc, JsonObject? change)
        {
            if (change == null) { e.Deleted.Add(originalUtc); e.Changed.Remove(originalUtc); }
            else
            {
                if (!e.Changed.TryGetValue(originalUtc, out var known)) e.Changed[originalUtc] = known = new JsonObject();
                foreach (var (k, v) in change) known[k] = v?.DeepClone();
            }
            e.Version = ++_version;
        }

        private static TimeZoneInfo Zone(JsonNode when) => TimeZoneInfo.FindSystemTimeZoneById((string)when["timeZone"]!);
        private static DateTime Wall(JsonNode when) => DateTime.Parse((string)when["dateTime"]!, C);
        private static DateTime Utc(JsonNode when) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(Wall(when), DateTimeKind.Unspecified), Zone(when));
        private static JsonObject AsUtc(DateTime d) => new() { ["dateTime"] = d.ToString("yyyy-MM-dd'T'HH:mm:ss.0000000", C), ["timeZone"] = "UTC" };

        private static JsonObject Finish(Ev e, JsonObject json, string id, string type, DateTime start, DateTime end)
        {
            json["id"] = id;
            json["type"] = type;
            json["changeKey"] = "v" + e.Version;
            json["originalStartTimeZone"] = (string)e.Json["start"]!["timeZone"]!;
            json["start"] = AsUtc(start);
            json["end"] = AsUtc(end);
            json["lastModifiedDateTime"] = "2026-07-01T07:00:00Z";
            return json;
        }

        private JsonObject Whole(Ev e) => Finish(e, (JsonObject)e.Json.DeepClone(), e.Id, e.Json["recurrence"] == null ? "singleInstance" : "seriesMaster", Utc(e.Json["start"]!), Utc(e.Json["end"]!));

        /// <summary>Le volte di una serie calcolate qui, senza usare niente di DockPost.</summary>
        private IEnumerable<JsonObject> Instances(Ev e, DateTime from, DateTime to)
        {
            var (first, zone) = (Wall(e.Json["start"]!), Zone(e.Json["start"]!));
            var length = Wall(e.Json["end"]!) - first;
            var (pattern, range) = (e.Json["recurrence"]!["pattern"]!, e.Json["recurrence"]!["range"]!);
            var days = pattern["daysOfWeek"]?.AsArray().Select(d => (string)d!).ToHashSet();
            int count = (string)range["type"]! == "numbered" ? (int)range["numberOfOccurrences"]! : int.MaxValue;
            var last = (string)range["type"]! == "endDate" ? DateTime.Parse((string)range["endDate"]!, C) : DateTime.MaxValue;
            for (var d = first; count > 0 && d.Date <= last && d < to.AddDays(2); d = d.AddDays(1))
            {
                if ((string)pattern["type"]! == "weekly" && !days!.Contains(d.DayOfWeek.ToString().ToLowerInvariant())) continue;
                count--;
                var start = TimeZoneInfo.ConvertTimeToUtc(d, zone);
                if (e.Deleted.Contains(start)) continue;
                var json = (JsonObject)e.Json.DeepClone();
                json.Remove("recurrence");
                var (s, f) = (start, TimeZoneInfo.ConvertTimeToUtc(d + length, zone));
                bool exception = e.Changed.TryGetValue(start, out var change);
                if (exception)
                {
                    foreach (var (k, v) in change!) json[k] = v?.DeepClone();
                    if (change["start"] is { } cs) s = Utc(cs);
                    if (change["end"] is { } ce) f = Utc(ce);
                }
                if (f <= from || s >= to) continue;
                Finish(e, json, e.Id + "." + start.ToString("yyyyMMddHHmmss", C), exception ? "exception" : "occurrence", s, f);
                json["seriesMasterId"] = e.Id;
                json["originalStart"] = start.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", C);
                yield return json;
            }
        }

        private IEnumerable<JsonObject> View(Ev e, DateTime from, DateTime to) =>
            e.Json["recurrence"] != null ? Instances(e, from, to) : Utc(e.Json["end"]!) > from && Utc(e.Json["start"]!) < to ? new[] { Whole(e) } : Array.Empty<JsonObject>();

        private static HttpResponseMessage Reply(HttpStatusCode status, JsonNode? body = null) => new(status) { Content = new StringContent(body?.ToJsonString() ?? "", Encoding.UTF8, "application/json") };
        public static HttpResponseMessage Error(HttpStatusCode status, string code) => Reply(status, new JsonObject { ["error"] = new JsonObject { ["code"] = code, ["message"] = "No." } });

        private HttpResponseMessage Page(List<JsonObject> items, Uri uri, string? delta)
        {
            var q = Query(uri);
            int skip = q.TryGetValue("$skip", out var s) ? int.Parse(s, C) : 0;
            var page = new JsonObject { ["value"] = new JsonArray(items.Skip(skip).Take(PageSize).Select(i => i.DeepClone()).ToArray()) };
            var rest = string.Join("&", q.Where(p => p.Key != "$skip").Select(p => p.Key + "=" + Uri.EscapeDataString(p.Value)));
            if (skip + PageSize < items.Count) page["@odata.nextLink"] = uri.GetLeftPart(UriPartial.Path) + "?" + rest + "&$skip=" + (skip + PageSize);
            else if (delta != null) page["@odata.deltaLink"] = delta;
            return Reply(HttpStatusCode.OK, page);
        }

        private static Dictionary<string, string> Query(Uri uri) =>
            uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries).Select(p => p.Split('=', 2)).ToDictionary(p => Uri.UnescapeDataString(p[0]), p => Uri.UnescapeDataString(p[1]));

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            var body = request.Content == null ? null : JsonNode.Parse(await request.Content.ReadAsStringAsync(cancel)) as JsonObject;
            lock (Events)
            {
                var path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath["/v1.0/".Length..]);
                Log.Add(request.Method + " " + path + (body == null ? "" : " " + body.ToJsonString()));
                if (Before?.Invoke(request) is { } early) return early;
                var answer = Handle(request.Method.Method, path, request.RequestUri, body);
                if (LoseNextPost && request.Method == HttpMethod.Post) { LoseNextPost = false; throw new HttpRequestException("connessione caduta"); }
                return answer;
            }
        }

        private HttpResponseMessage Handle(string method, string path, Uri uri, JsonObject? body)
        {
            var q = Query(uri);
            var parts = path.Split('/');
            DateTime Q(string name) => DateTime.Parse(q[name], C, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal);
            if (path == "me/calendars") return Page(Calendars, uri, null);
            if (path == "me/calendarView/delta")
            {
                var (from, to) = (Q("startDateTime"), Q("endDateTime"));
                int since = q.TryGetValue("since", out var s) ? int.Parse(s, C) : 0;
                var items = Events.Values.Where(e => e.Calendar == "main" && e.Version > since).SelectMany(e => View(e, from, to)).ToList();
                if (since > 0) { items.AddRange(Events.Values.Where(e => e.Calendar == "main" && e.Version > since && !View(e, from, to).Any()).Select(e => new JsonObject { ["id"] = e.Id, ["@removed"] = new JsonObject { ["reason"] = "deleted" } })); items.AddRange(_removed.Where(r => r.Value > since).Select(r => new JsonObject { ["id"] = r.Key, ["@removed"] = new JsonObject { ["reason"] = "deleted" } })); }
                return Page(items, uri, $"https://graph.microsoft.com/v1.0/me/calendarView/delta?startDateTime={q["startDateTime"]}&endDateTime={q["endDateTime"]}&since={_version}");
            }
            if (path == "me/events" && method == "GET")
            {
                var uid = q["$filter"].Split('\'')[1];
                return Page(Events.Values.Where(e => (string?)e.Json["iCalUId"] == uid).Select(Whole).ToList(), uri, null);
            }
            if (parts[1] == "calendars")
            {
                if (parts[3] == "calendarView") return Page(Events.Values.Where(e => e.Calendar == parts[2]).SelectMany(e => View(e, Q("startDateTime"), Q("endDateTime"))).ToList(), uri, null);
                // creazione: lo stesso transactionId non crea due volte
                if (Events.Values.Any(e => (string?)e.Json["transactionId"] == (string?)body!["transactionId"])) return Error(HttpStatusCode.Conflict, "ErrorDuplicateTransactionId");
                body!["isOrganizer"] = true;
                body["body"] ??= new JsonObject { ["contentType"] = "text", ["content"] = "" };
                body["location"] ??= new JsonObject { ["displayName"] = "" };
                return Reply(HttpStatusCode.Created, Whole(Put(parts[2], (JsonObject)body.DeepClone())));
            }
            var ids = parts[2].Split('.');
            if (!Events.TryGetValue(ids[0], out var ev)) return Error(HttpStatusCode.NotFound, "ErrorItemNotFound");
            DateTime? key = ids.Length > 1 ? DateTime.ParseExact(ids[1], "yyyyMMddHHmmss", C, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal) : null;
            if (key is { } k && ev.Deleted.Contains(k)) return Error(HttpStatusCode.NotFound, "ErrorItemNotFound");
            if (parts.Length > 3 && parts[3] == "instances") return Page(Instances(ev, Q("startDateTime"), Q("endDateTime")).ToList(), uri, null);
            if (parts.Length > 3)
            {
                var status = new JsonObject { ["response"] = parts[3] switch { "accept" => "accepted", "tentativelyAccept" => "tentativelyAccepted", _ => "declined" } };
                if (key is { } o) { if (parts[3] == "decline") TouchOne(ev, o, null); else TouchOne(ev, o, new JsonObject { ["responseStatus"] = status }); }
                else if (parts[3] == "decline") Remove(ev.Id);
                else Touch(ev, j => { j["responseStatus"] = status; j["showAs"] = parts[3] == "accept" ? "busy" : "tentative"; });
                return Reply(HttpStatusCode.Accepted);
            }
            switch (method)
            {
                case "DELETE":
                    if (key is { } d) TouchOne(ev, d, null); else Remove(ev.Id);
                    return Reply(HttpStatusCode.NoContent);
                case "PATCH":
                    if (key is { } p) TouchOne(ev, p, body);
                    else
                    {
                        Touch(ev, j => { foreach (var (n, v) in body!) j[n] = v?.DeepClone(); });
                        // come Exchange: cambiare ora o regola rifà le volte
                        if (body!.ContainsKey("start") || body.ContainsKey("recurrence")) { ev.Changed.Clear(); ev.Deleted.Clear(); }
                    }
                    break;
            }
            if (key is { } g)
            {
                var one = Instances(ev, g.AddDays(-400), g.AddDays(400)).FirstOrDefault(i => (string)i["id"]! == parts[2]);
                return one == null ? Error(HttpStatusCode.NotFound, "ErrorItemNotFound") : Reply(HttpStatusCode.OK, one);
            }
            return Reply(HttpStatusCode.OK, Whole(ev));
        }
    }
}

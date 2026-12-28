using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using DockPost.Engine;
using DockPost.Engine.Calendars;

namespace DockPost.Checks
{
    /// <summary>Il calendario Microsoft con un finto server: scarico, modifiche nei due sensi, conflitti, rete assente, inviti.</summary>
    internal static class CalendarSyncChecks
    {
        private static readonly TimeZoneInfo Rome = CalendarChecks.Rome;

        public static void Run(Action<bool, string> check, Func<string, string> temp)
        {
            Rules(check);
            var graph = new FakeGraph();
            var store = new CalendarStore(temp("cal-ms"), Rome);
            var local = store.AddCalendar("Sul computer", "#0897A8");
            var sync = new CalendarAccountSync(store, "a1", _ => Task.FromResult("gettone"), graph);
            IReadOnlyList<SyncNotice> Sync(bool full = false) => sync.SyncAsync(full, CancellationToken.None).GetAwaiter().GetResult();
            Exception? Fails(bool full = false) { try { Sync(full); return null; } catch (Exception ex) { return ex; } }

            // un lunedì del prossimo mese: dentro il periodo scaricato in qualsiasi giorno si facciano i controlli
            var monday = DateTime.Today.AddDays(35);
            while (monday.DayOfWeek != DayOfWeek.Monday) monday = monday.AddDays(1);
            DateTime D(int day, double hour = 0) => monday.AddDays(day).AddHours(hour);
            DateTime U(int day, double hour) => TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(D(day, hour), DateTimeKind.Unspecified), Rome);
            IReadOnlyList<EventItem> All(string title, int from = 0, int to = 28) => store.Occurrences(D(from), D(to)).Where(i => i.Title == title).ToList();
            string Starts(string title) => string.Join(" ", All(title).Select(i => $"{(i.Start.Date - monday).Days}-{i.Start:HH:mm}"));
            string C(string remote) => store.Calendars().First(c => c.RemoteId == remote).Id;
            EventEdit New(string title, int day, double hour, string calendar, RepeatRule? rule = null) => new() { CalendarId = calendar, Title = title, Start = D(day, hour), End = D(day, hour + 1), Repeat = rule ?? RepeatRule.None, ReminderMinutes = 15 };

            // ---- primo scarico
            var visit = graph.Add("Visita", D(1, 10), D(1, 11), more: j => { j["location"] = new JsonObject { ["displayName"] = "Studio, piano 2" }; j["body"] = new JsonObject { ["contentType"] = "text", ["content"] = "Portare i documenti\r\ne la tessera" }; j["showAs"] = "oof"; });
            var team = graph.Add("Reparto", D(0, 9), D(0, 10), recurrence: FakeGraph.Weekly(monday, null, "monday"));
            graph.TouchOne(team, U(7, 9), new JsonObject { ["start"] = FakeGraph.When(D(8, 15)), ["end"] = FakeGraph.When(D(8, 16)), ["subject"] = "Reparto" });
            graph.TouchOne(team, U(14, 9), null);
            graph.Add("Ferie", D(2), D(4), more: j => { j["isAllDay"] = true; j["start"]!["timeZone"] = "UTC"; j["end"]!["timeZone"] = "UTC"; });
            graph.Add("Turno", D(3, 6), D(3, 14), "side");
            graph.Add("Festa", D(4), D(5), "hol", more: j => { j["isAllDay"] = true; j["start"]!["timeZone"] = "UTC"; j["end"]!["timeZone"] = "UTC"; });
            graph.Add("Vecchio", DateTime.Now.AddMinutes(-20), DateTime.Now.AddMinutes(40));
            check(Sync(true).Count == 0, "primo scarico senza avvisi");
            var calendars = store.Calendars();
            check(string.Join(" ", calendars.Select(c => c.Name + (c.ReadOnly ? "*" : ""))).EndsWith("Calendario Turni Festività*") && calendars.Count == 4 && calendars.Count(c => c.IsDefault) == 1, "i calendari dell'account accanto a quello locale; quello condiviso da altri no, le festività in sola lettura");
            check(All("Visita").Single() is { Location: "Studio, piano 2", ShowAs: ShowAs.Away, ReminderMinutes: 15, Start.Hour: 10 } v0 && store.Load(v0, true)!.Notes.ReplaceLineEndings("\n") == "Portare i documenti\ne la tessera", "un appuntamento con tutti i suoi campi");
            check(Starts("Reparto") == "0-09:00 8-15:00 21-09:00", $"serie: una volta spostata e una tolta ({Starts("Reparto")})");
            check(All("Reparto", 0, 200).All(i => i.End - i.Start == TimeSpan.FromHours(1)) && All("Reparto", 21, 220).All(i => i.Start.Hour == 9), "alle 9 anche dopo il cambio dell'ora");
            check(All("Ferie").Single() is { AllDay: true, Length.TotalDays: 2 } && All("Turno").Count == 1 && All("Festa").Count == 1, "giornate intere, calendario secondario e festività");
            check(store.DueReminders(DateTimeOffset.Now).Count == 0, "il primo scarico non ripete promemoria già passati");

            // ---- cambia online
            graph.Log.Clear();
            Sync();
            check(graph.Log.Count(l => !l.Contains("delta")) == 0, "se non cambia niente basta una richiesta");
            graph.Touch(visit, j => { j["subject"] = "Visita medica"; j["start"] = FakeGraph.When(D(1, 12)); j["end"] = FakeGraph.When(D(1, 13)); });
            graph.TouchOne(team, U(21, 9), null);
            var lunch = graph.Add("Pranzo", D(2, 13), D(2, 14));
            Sync();
            check(Starts("Visita medica") == "1-12:00" && All("Visita").Count == 0 && Starts("Reparto") == "0-09:00 8-15:00" && Starts("Pranzo") == "2-13:00", "le modifiche fatte altrove arrivano");
            graph.Remove(lunch.Id);
            Sync();
            check(All("Pranzo").Count == 0, "e anche le eliminazioni");

            // ---- cambia qui
            store.Save(New("Dal computer", 1, 15, C("main")));
            check(store.HasPending("a1") && All("Dal computer").Count == 1, "si vede subito, prima di partire");
            graph.Log.Clear();
            Sync();
            var made = graph.Events.Values.Single(e => (string?)e.Json["subject"] == "Dal computer");
            check(!store.HasPending("a1") && All("Dal computer").Count == 1 && (string?)made.Json["start"]!["timeZone"] == "W. Europe Standard Time" && (string?)made.Json["start"]!["dateTime"] == D(1, 15).ToString("s"), "creato online una volta sola, con l'ora e il fuso");
            Sync(true);
            check(All("Dal computer").Count == 1 && graph.Count("POST") == 1, "riletto: resta uno");
            var mine = All("Dal computer").Single();
            store.Move(mine, D(2, 16), D(2, 17), true);
            graph.Log.Clear();
            Sync();
            var patch = graph.Log.Single(l => l.StartsWith("PATCH"));
            check(patch.Contains("start") && !patch.Contains("subject") && !patch.Contains("body") && !patch.Contains("isReminderOn"), "spostare manda solo l'orario");
            check(Starts("Dal computer") == "2-16:00" && store.Undo(), "spostato, e si può annullare");
            Sync();
            check((string?)made.Json["start"]!["dateTime"] == D(1, 15).ToString("s"), "l'annullamento arriva online");
            store.Move(All("Dal computer").Single(), D(3, 9), D(3, 10), true);
            store.Undo();
            check(!store.HasPending("a1"), "spostato e annullato prima di partire: niente da mandare");
            store.Delete(All("Dal computer").Single(), true);
            Sync();
            check(!graph.Events.ContainsKey(made.Id), "eliminato online");
            store.Undo();
            Sync();
            check(graph.Events.Values.Count(e => (string?)e.Json["subject"] == "Dal computer") == 1 && All("Dal computer").Count == 1, "eliminazione annullata: torna anche online");
            store.Save(New("Mai partito", 1, 18, C("main")));
            store.Delete(All("Mai partito").Single(), true);
            graph.Log.Clear();
            Sync();
            check(!store.HasPending("a1") && graph.Count("POST") + graph.Count("DELETE") == 0, "creato ed eliminato senza rete: non parte niente");
            store.Save(New("In sola lettura", 1, 9, C("side")));
            bool refused = false;
            try { store.Save(New("Vietato", 1, 9, C("hol"))); } catch (InvalidOperationException) { refused = true; }
            check(refused && All("Vietato").Count == 0, "nelle festività non si scrive");
            Sync();
            check(graph.Events.Values.Single(e => (string?)e.Json["subject"] == "In sola lettura").Calendar == "side", "nel calendario secondario scelto");

            store.Save(New("Tra cinque anni", 1825, 9, C("main")));
            Sync();
            Sync();
            Sync(true);
            check(All("Tra cinque anni", 1825, 1826).Count == 1 && graph.Events.Values.Any(e => (string?)e.Json["subject"] == "Tra cinque anni"), "un appuntamento oltre il periodo scaricato non sparisce");

            // ---- serie
            store.Save(New("Corso", 0, 18, C("main"), new RepeatRule(RepeatKind.Weekly, new[] { DayOfWeek.Monday, DayOfWeek.Wednesday }, null, 6)));
            store.Move(All("Corso")[1], D(3, 19), D(3, 20), false);
            store.Delete(All("Corso")[2], false);
            var wanted = Starts("Corso");
            Sync();
            var course = graph.Events.Values.Single(e => (string?)e.Json["subject"] == "Corso");
            check(wanted == "0-18:00 3-19:00 9-18:00 14-18:00 16-18:00" && Starts("Corso") == wanted && course.Changed.Count == 1 && course.Deleted.Count == 1 && !store.HasPending("a1"), $"serie nuova con una volta spostata e una tolta: online uguale ({Starts("Corso")})");
            store.Move(All("Corso").Last(), D(16, 17), D(16, 18), true);
            wanted = Starts("Corso");
            Sync();
            check(wanted == "0-17:00 3-19:00 9-17:00 14-17:00 16-17:00" && Starts("Corso") == wanted && course.Changed.Count == 1 && course.Deleted.Count == 1, $"tutta la serie un'ora prima: le volte cambiate a mano restano ({Starts("Corso")})");
            graph.Log.Clear();
            var third = store.Load(All("Corso")[2], false)!;
            third.Title = "Corso";
            third.Location = "Aula 3";
            store.Save(third, All("Corso")[2], false);
            Sync();
            check(graph.Count("PATCH") == 1 && graph.Log.Single(l => l.StartsWith("PATCH")).Contains($"{course.Id}.") && All("Corso").Count(i => i.Location == "Aula 3") == 1, "un luogo diverso per una volta sola");

            // ---- conflitti
            var talk = graph.Add("Colloquio", D(4, 9), D(4, 10));
            var gone = graph.Add("Annullato altrove", D(4, 11), D(4, 12));
            Sync();
            store.Move(All("Colloquio").Single(), D(4, 14), D(4, 15), true);
            store.Move(All("Annullato altrove").Single(), D(4, 16), D(4, 17), true);
            graph.Touch(talk, j => { j["start"] = FakeGraph.When(D(5, 8)); j["end"] = FakeGraph.When(D(5, 9)); });
            graph.Remove(gone.Id);
            var notices = Sync();
            check(notices.Count == 2 && notices.Any(n => n is { Kind: SyncNoticeKind.Conflict, Title: "Colloquio" }) && notices.Any(n => n is { Kind: SyncNoticeKind.Gone, Title: "Annullato altrove" }), "cambiato qui e altrove: due avvisi");
            check(Starts("Colloquio") == "5-08:00" && All("Annullato altrove").Count == 0 && !store.HasPending("a1") && (string?)talk.Json["start"]!["dateTime"] == D(5, 8).ToString("s"), "resta la versione online");
            store.Move(All("Colloquio").Single(), D(5, 10), D(5, 11), true);
            graph.Touch(talk, j => j["categories"] = new JsonArray("Blu"));
            check(Sync().Count == 0 && Starts("Colloquio") == "5-10:00", "una categoria cambiata altrove non è un conflitto");
            store.Delete(All("Colloquio").Single(), true);
            graph.Touch(talk, j => j["subject"] = "Colloquio importante");
            check(Sync().Single().Kind == SyncNoticeKind.Conflict && All("Colloquio importante").Count == 1 && graph.Events.ContainsKey(talk.Id), "eliminato qui ma cambiato altrove: non si elimina");

            // ---- rete e errori
            graph.Before = _ => throw new HttpRequestException("senza rete");
            store.Save(New("Senza rete", 6, 9, C("main")));
            check(Fails() is HttpRequestException && store.HasPending("a1") && All("Senza rete").Count == 1, "senza rete: resta qui, da mandare");
            graph.Before = null;
            graph.LoseNextPost = true;
            check(Fails() is HttpRequestException && store.HasPending("a1"), "la risposta si perde per strada");
            Sync();
            check(graph.Events.Values.Count(e => (string?)e.Json["subject"] == "Senza rete") == 1 && All("Senza rete").Count == 1 && !store.HasPending("a1"), "il secondo tentativo non lo crea due volte");
            store.Save(New("Vietato online", 6, 11, C("main")));
            graph.Before = r => FakeGraph.Error(HttpStatusCode.Forbidden, "ErrorAccessDenied");
            check(Fails() is GraphException { NeedsSignIn: true } && store.HasPending("a1"), "permesso tolto: le modifiche aspettano");
            graph.Before = r => r.Method == HttpMethod.Post ? FakeGraph.Error(HttpStatusCode.BadRequest, "ErrorInvalidRequest") : null;
            notices = Sync();
            check(notices.Single() is { Kind: SyncNoticeKind.KeptLocally } kept && kept.Detail == local.Name && All("Vietato online").Single().CalendarId == local.Id, "un appuntamento nuovo rifiutato passa sul computer, non si perde");
            graph.Before = r => { var m = new HttpResponseMessage(HttpStatusCode.TooManyRequests); m.Headers.RetryAfter = new(TimeSpan.FromSeconds(90)); return m; };
            check(Fails() is GraphBusyException { Wait.TotalSeconds: 90, Everything: true }, "Microsoft chiede di aspettare 90 secondi");
            store.Save(New("Uno rotto", 6, 13, C("main")));
            graph.Add("Intanto", D(6, 15), D(6, 16));
            graph.Before = r => r.Method == HttpMethod.Post ? FakeGraph.Error(HttpStatusCode.InternalServerError, "ErrorInternalServerError") : null;
            check(Fails() is GraphBusyException { Everything: false } && All("Intanto").Count == 1 && store.HasPending("a1"), "una modifica che non passa non ferma la lettura");
            graph.Before = r => r.RequestUri!.Query.Contains("since") ? FakeGraph.Error(HttpStatusCode.Gone, "SyncStateNotFound") : null;
            graph.Remove(graph.Events.Values.Single(e => (string?)e.Json["subject"] == "Intanto").Id);
            check(Sync().Count == 0 && All("Intanto").Count == 0 && All("Uno rotto").Count == 1, "segno scaduto: si rilegge tutto");
            graph.Before = r => { var m = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"value\":[],\"@odata.nextLink\":\"https://altrove.example.com/v1.0/me/calendars\"}") }; return m; };
            graph.Log.Clear();
            check(Fails(true) is GraphException { Code: "BadAddress" } && graph.Log.Count == 1, "il gettone non va a un altro indirizzo");
            graph.Before = null;

            // ---- spostare tra calendari
            store.Save(New("Trasloco", 6, 17, local.Id));
            var move = store.Load(All("Trasloco").Single(), true)!;
            move.CalendarId = C("main");
            store.Save(move, All("Trasloco").Single());
            Sync();
            check(graph.Events.Values.Single(e => (string?)e.Json["subject"] == "Trasloco").Calendar == "main" && All("Trasloco").Count == 1, "dal computer al calendario online");
            move = store.Load(All("Trasloco").Single(), true)!;
            move.CalendarId = C("side");
            store.Save(move, All("Trasloco").Single());
            Sync(true);
            check(graph.Events.Values.Single(e => (string?)e.Json["subject"] == "Trasloco").Calendar == "side" && All("Trasloco").Count == 1, "e da un calendario online all'altro");

            // ---- riunioni e inviti
            graph.Add("Con tre persone", D(9, 9), D(9, 10), more: j => { j["attendees"] = new JsonArray(new JsonObject(), new JsonObject(), new JsonObject()); j["organizer"] = Person("giulia@example.com"); j["isOnlineMeeting"] = true; });
            const string uid = "invito-7@example.com";
            var meeting = graph.Add("Riunione con Anna", D(10, 15), D(10, 16), more: j => { j["isOrganizer"] = false; j["iCalUId"] = GraphEvents.Wrapped(uid); j["organizer"] = Person("anna@example.com"); j["responseStatus"] = new JsonObject { ["response"] = "notResponded" }; j["showAs"] = "tentative"; });
            Invitation Invite(string uidOf, string method = "REQUEST") => Invitation.Read(CalendarChecks.Invite(method, 0, D(10, 15).ToString("yyyyMMdd'T'HHmmss"), D(10, 16).ToString("yyyyMMdd'T'HHmmss"), uid: uidOf), Rome)!;
            store.Answer(Invite(uid), InviteResponse.Accepted, local.Id, 15);
            check(All("Riunione con Anna").Single().CalendarId == local.Id, "invito accettato sul computer prima del collegamento");
            Sync();
            check(All("Con tre persone").Single() is { Invitees: 3, Response: InviteResponse.None } big && store.Load(big, true)!.OnlineMeeting, "una riunione propria sa quanti invitati ha");
            check(All("Riunione con Anna").Single() is { Response: InviteResponse.Pending, Organizer: "anna@example.com" } p0 && p0.CalendarId == C("main"), "lo stesso invito online si vede una volta sola, ancora senza risposta");
            check(store.StateOf(Invite(uid)) is { Response: InviteResponse.Pending }, "e il messaggio lo riconosce");
            graph.Log.Clear();
            check(sync.RespondAsync(Invite(uid), InviteResponse.Accepted, true, CancellationToken.None).GetAwaiter().GetResult() && graph.Log.Any(l => l.Contains("/accept {\"sendResponse\":true}")) && All("Riunione con Anna").Single() is { Response: InviteResponse.Accepted, ShowAs: ShowAs.Busy }, "Accetta passa da Microsoft");
            graph.Add("Appena arrivata", D(11, 15), D(11, 16), more: j => { j["isOrganizer"] = false; j["iCalUId"] = "nuovo@example.com"; j["organizer"] = Person("anna@example.com"); });
            check(sync.RespondAsync(Invite("nuovo@example.com"), InviteResponse.Tentative, false, CancellationToken.None).GetAwaiter().GetResult() && All("Appena arrivata").Single().Response == InviteResponse.Tentative, "anche un invito non ancora scaricato");
            Sync(true);
            check(All("Appena arrivata").Count == 1, "e non si raddoppia");
            check(sync.RespondAsync(Invite(uid), InviteResponse.Declined, true, CancellationToken.None).GetAwaiter().GetResult() && All("Riunione con Anna").Count == 0 && !graph.Events.ContainsKey(meeting.Id), "Rifiuta lo toglie online, e la copia sul computer non ricompare");
            check(!sync.RespondAsync(Invite("sconosciuto@example.com"), InviteResponse.Accepted, true, CancellationToken.None).GetAwaiter().GetResult(), "un invito che lì non c'è: si risponde per posta");
            var course2 = graph.Add("Lezioni", D(0, 11), D(0, 12), recurrence: FakeGraph.Weekly(monday, 4, "monday"), more: j => { j["isOrganizer"] = false; j["iCalUId"] = "lezioni@example.com"; j["organizer"] = Person("anna@example.com"); });
            Sync();
            var once = Invitation.Read(CalendarChecks.Invite("REQUEST", 1, D(7, 11).ToString("yyyyMMdd'T'HHmmss"), D(7, 12).ToString("yyyyMMdd'T'HHmmss"), $"RECURRENCE-ID;TZID=W. Europe Standard Time:{D(7, 11):yyyyMMdd'T'HHmmss}\n", uid: "lezioni@example.com"), Rome)!;
            check(sync.RespondAsync(once, InviteResponse.Declined, true, CancellationToken.None).GetAwaiter().GetResult() && course2.Deleted.Count == 1 && Starts("Lezioni") == "0-11:00 14-11:00 21-11:00", $"rifiutare una volta sola di una serie ({Starts("Lezioni")})");

            // ---- calendari che cambiano, scollegare
            check(!store.DeleteCalendar(C("side")) && !store.DeleteCalendar(local.Id), "i calendari online non si eliminano, e uno sul computer resta sempre");
            graph.Calendars.RemoveAt(1);
            graph.Calendars[0]["name"] = "Lavoro";
            Sync(true);
            check(store.Calendars().Count == 3 && store.Calendars().Any(c => c.Name == "Lavoro"), "calendario tolto e rinominato online");
            int online = graph.Events.Count;
            store.Disconnect("a1");
            check(store.Calendars().Single().Id == local.Id && graph.Events.Count == online && All("Vietato online").Count == 1, "scollegato: qui restano i calendari del computer, online non cambia niente");

            // ---- velocità
            var big2 = new FakeGraph { PageSize = 200 };
            for (int i = 0; i < 1500; i++) big2.Add("N" + i, D(i % 200, 8 + i % 8), D(i % 200, 9 + i % 8));
            for (int i = 0; i < 20; i++) big2.Add("S" + i, D(0, 8), D(0, 9), recurrence: FakeGraph.Weekly(monday, null, "monday", "thursday"));
            var bigStore = new CalendarStore(temp("cal-ms-big"), Rome);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            new CalendarAccountSync(bigStore, "b", _ => Task.FromResult("x"), big2).SyncAsync(true, CancellationToken.None).GetAwaiter().GetResult();
            check(bigStore.Occurrences(D(0), D(7)).Count > 60 && watch.ElapsedMilliseconds < 15000, $"1.500 appuntamenti e 20 serie in {watch.ElapsedMilliseconds} ms");
        }

        private static JsonObject Person(string address) => new() { ["emailAddress"] = new JsonObject { ["name"] = "Nome \"finto\"", ["address"] = address } };

        /// <summary>Ogni regola di Microsoft, letta e riscritta, torna uguale; e dà le date giuste.</summary>
        private static void Rules(Action<bool, string> check)
        {
            var cases = new (string Name, string Pattern, string Range, string Start, string Dates)[]
            {
                ("ogni 2 giorni, 3 volte", "\"type\":\"daily\",\"interval\":2", "\"type\":\"numbered\",\"numberOfOccurrences\":3", "2026-03-27T08:00:00", "27/03 29/03 31/03"),
                ("ogni 2 settimane", "\"type\":\"weekly\",\"interval\":2,\"daysOfWeek\":[\"monday\",\"friday\"],\"firstDayOfWeek\":\"sunday\"", "\"type\":\"endDate\",\"endDate\":\"2026-03-20\"", "2026-03-02T08:00:00", "02/03 06/03 16/03 20/03"),
                ("il 31 di ogni mese", "\"type\":\"absoluteMonthly\",\"interval\":1,\"dayOfMonth\":31", "\"type\":\"numbered\",\"numberOfOccurrences\":4", "2026-01-31T08:00:00", "31/01 28/02 31/03 30/04"),
                ("l'ultimo venerdì", "\"type\":\"relativeMonthly\",\"interval\":1,\"daysOfWeek\":[\"friday\"],\"index\":\"last\"", "\"type\":\"numbered\",\"numberOfOccurrences\":3", "2026-01-30T08:00:00", "30/01 27/02 27/03"),
                ("il primo giorno feriale", "\"type\":\"relativeMonthly\",\"interval\":1,\"daysOfWeek\":[\"monday\",\"tuesday\",\"wednesday\",\"thursday\",\"friday\"],\"index\":\"first\"", "\"type\":\"numbered\",\"numberOfOccurrences\":3", "2026-01-01T08:00:00", "01/01 02/02 02/03"),
                ("ogni anno", "\"type\":\"absoluteYearly\",\"interval\":1,\"dayOfMonth\":15,\"month\":4", "\"type\":\"numbered\",\"numberOfOccurrences\":2", "2026-04-15T08:00:00", "15/04 15/04"),
                ("il secondo martedì di maggio", "\"type\":\"relativeYearly\",\"interval\":1,\"daysOfWeek\":[\"tuesday\"],\"index\":\"second\",\"month\":5", "\"type\":\"numbered\",\"numberOfOccurrences\":2", "2026-05-12T08:00:00", "12/05 11/05"),
            };
            foreach (var (name, pattern, range, start, dates) in cases)
            {
                using var json = JsonDocument.Parse("{\"subject\":\"R\",\"isAllDay\":false,\"type\":\"seriesMaster\",\"originalStartTimeZone\":\"W. Europe Standard Time\",\"start\":{\"dateTime\":\"" + start
                    + "\",\"timeZone\":\"UTC\"},\"end\":{\"dateTime\":\"" + start.Replace("08:", "09:") + "\",\"timeZone\":\"UTC\"},\"recurrence\":{\"pattern\":{" + pattern + "},\"range\":{" + range
                    + ",\"startDate\":\"" + start[..10] + "\",\"recurrenceTimeZone\":\"W. Europe Standard Time\"}}}");
                var e = GraphEvents.Single(json.RootElement, Rome);
                var holder = new Ical.Net.Calendar();
                holder.Events.Add(e);
                var found = string.Join(" ", EventCodec.Items("", "x", holder, new DateTime(2026, 1, 1), new DateTime(2028, 1, 1), Rome).Select(i => i.Start.ToString("dd/MM")));
                var back = GraphEvents.Changes(e, null, true, Rome)["recurrence"]!;
                using var original = JsonDocument.Parse(json.RootElement.GetProperty("recurrence").GetRawText());
                bool same = original.RootElement.GetProperty("pattern").EnumerateObject().All(p => JsonNode.DeepEquals(back["pattern"]![p.Name], JsonNode.Parse(p.Value.GetRawText())))
                            && original.RootElement.GetProperty("range").EnumerateObject().All(p => JsonNode.DeepEquals(back["range"]![p.Name], JsonNode.Parse(p.Value.GetRawText())));
                check(found == dates && same, $"regola Microsoft: {name} ({found}){(same ? "" : " " + back.ToJsonString())}");
            }
            check(GraphEvents.Uid(GraphEvents.Wrapped("abc@google.com")) == "abc@google.com" && GraphEvents.Uid("040000008200e00074c5b7101a82e00800000000") == "040000008200E00074C5B7101A82E00800000000", "gli UID di altri programmi si riconoscono");
        }
    }
}

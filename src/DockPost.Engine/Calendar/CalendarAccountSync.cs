using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Ical.Net.CalendarComponents;

namespace DockPost.Engine.Calendars
{
    public enum SyncNoticeKind
    {
        /// <summary>Cambiato qui e online: resta la versione online.</summary>
        Conflict,
        /// <summary>Cambiato qui ma eliminato online: non c'è più.</summary>
        Gone,
        /// <summary>Microsoft non accetta la modifica: resta com'era.</summary>
        Refused,
        /// <summary>Microsoft non accetta l'appuntamento nuovo: è passato a un calendario del computer (Detail).</summary>
        KeptLocally,
    }

    /// <summary>Una cosa da dire all'utente dopo la sincronizzazione.</summary>
    public sealed record SyncNotice(SyncNoticeKind Kind, string Title, string Detail = "");

    /// <summary>
    /// Tiene uguali i calendari Microsoft di un account e la loro copia sul computer: prima manda le modifiche fatte
    /// qui, poi legge quelle fatte altrove. Una sincronizzazione alla volta.
    /// </summary>
    public sealed class CalendarAccountSync
    {
        /// <summary>Ogni quanto si rileggono gli elenchi interi (calendari secondari).</summary>
        public static readonly TimeSpan FullEvery = TimeSpan.FromMinutes(5);
        private static readonly TimeSpan WindowMoves = TimeSpan.FromDays(7);

        private readonly CalendarStore _store;
        private readonly string _account;
        private readonly GraphCalendar _graph;
        private readonly SemaphoreSlim _one = new(1, 1);
        private readonly CancellationTokenSource _stop = new();
        private DateTime _calendarsRead;
        /// <summary>La versione lasciata dall'ultimo invio: se è ancora quella nessun altro ha cambiato niente.</summary>
        private readonly Dictionary<string, string> _sent = new();

        public CalendarAccountSync(CalendarStore store, string accountId, Func<CancellationToken, Task<string>> token, HttpMessageHandler? handler = null)
        {
            _store = store;
            _account = accountId;
            _graph = new GraphCalendar(token, handler);
        }

        private TimeZoneInfo Zone => _store.Zone;

        /// <summary>Ferma quello che sta facendo e non ricomincia più (account scollegato).</summary>
        public void Stop()
        {
            _stop.Cancel();
            if (_one.Wait(TimeSpan.FromSeconds(5))) _one.Release();
        }

        /// <param name="full">Rilegge anche l'elenco dei calendari e quelli secondari (Sincronizza, primo collegamento).</param>
        public async Task<IReadOnlyList<SyncNotice>> SyncAsync(bool full, CancellationToken cancel)
        {
            using var both = CancellationTokenSource.CreateLinkedTokenSource(cancel, _stop.Token);
            cancel = both.Token;
            await _one.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                var notices = new List<SyncNotice>();
                var failed = await PushAll(notices, cancel).ConfigureAwait(false);
                if (full || DateTime.UtcNow - _calendarsRead > FullEvery)
                {
                    await ReadCalendars(cancel).ConfigureAwait(false);
                    _calendarsRead = DateTime.UtcNow;
                }
                foreach (var calendar in _store.Calendars().Where(c => c.AccountId == _account)) await Pull(calendar, full, cancel).ConfigureAwait(false);
                if (failed != null && notices.Count == 0) throw failed;
                return notices;
            }
            finally { _one.Release(); }
        }

        // ---- Lettura -------------------------------------------------------------------------------------

        private static readonly Dictionary<string, string> Colors = new()
        {
            ["lightBlue"] = "#0078D4", ["lightGreen"] = "#2E8B57", ["lightOrange"] = "#E8710A", ["lightGray"] = "#5F6B76", ["lightYellow"] = "#B58900",
            ["lightTeal"] = "#0897A8", ["lightPink"] = "#C239B3", ["lightBrown"] = "#8E562E", ["lightRed"] = "#D93A3A",
        };

        private async Task ReadCalendars(CancellationToken cancel)
        {
            var (items, _) = await _graph.ListAsync("me/calendars?$top=100", cancel).ConfigureAwait(false);
            static bool Is(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
            var calendars = new List<RemoteCalendar>();
            foreach (var c in items)
            {
                if (GraphEvents.Str(c, "id") is not { Length: > 0 } id || Is(c, "isSharedWithMe")) continue;
                bool main = Is(c, "isDefaultCalendar");
                var color = GraphEvents.Str(c, "hexColor") is { Length: 7 } hex && hex[0] == '#' && hex.Skip(1).All(char.IsAsciiHexDigit) ? hex : Colors.GetValueOrDefault(GraphEvents.Str(c, "color") ?? "", main ? "#0078D4" : "#5F6B76");
                calendars.Add(new RemoteCalendar(id, GraphEvents.Str(c, "name") ?? "Calendar", color, !Is(c, "canEdit"), main));
            }
            // un elenco vuoto è un errore del server, non un account senza calendari: non si butta via niente
            if (calendars.Count == 0) throw new GraphException(HttpStatusCode.BadGateway, "NoCalendars", "No calendars.");
            cancel.ThrowIfCancellationRequested();
            _store.SetRemoteCalendars(_account, calendars.OrderByDescending(c => c.IsDefault).ToList());
        }

        private static string Utc(DateTime d) => d.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        private static string Range(DateTime from, DateTime to) => $"startDateTime={Utc(from)}&endDateTime={Utc(to)}";

        private async Task Pull(CalendarInfo calendar, bool full, CancellationToken cancel)
        {
            var state = _store.State(calendar.Id);
            var now = DateTime.UtcNow;
            var today = now.Date;
            var (from, to) = (today.AddYears(-1), today.AddYears(2));
            bool first = state.Synced <= DateTime.UnixEpoch;
            bool moved = first || from - state.WindowStart > WindowMoves;
            if (calendar.IsDefault && !moved && state.DeltaLink != null)
            {
                try
                {
                    var (changes, link) = await _graph.ListAsync(state.DeltaLink, cancel).ConfigureAwait(false);
                    await ApplyChanges(calendar, changes, state, cancel).ConfigureAwait(false);
                    _store.SetState(calendar.Id, state with { DeltaLink = link ?? state.DeltaLink, Synced = now });
                    await Refresh(calendar, state, cancel).ConfigureAwait(false);
                    return;
                }
                // il segno è scaduto: si rilegge tutto
                catch (GraphException ex) when (ex.Status is HttpStatusCode.Gone or HttpStatusCode.BadRequest or HttpStatusCode.NotFound) { }
            }
            else if (!calendar.IsDefault && !full && !moved && now - state.Synced < FullEvery) { await Refresh(calendar, state, cancel).ConfigureAwait(false); return; }

            var window = new RemoteState(null, from, to, now);
            var path = calendar.IsDefault ? "me/calendarView/delta?" : $"me/calendars/{GraphCalendar.Id(calendar.RemoteId!)}/calendarView?$top=200&";
            var (items, delta) = await _graph.ListAsync(path + Range(from, to), cancel).ConfigureAwait(false);
            await ApplyAll(calendar, items, window, first, cancel).ConfigureAwait(false);
            _store.SetState(calendar.Id, window with { DeltaLink = delta });
            await Refresh(calendar, window, cancel).ConfigureAwait(false);
        }

        private static bool Removed(JsonElement e) => e.TryGetProperty("@removed", out _);
        private static string IdOf(JsonElement e) => GraphEvents.Str(e, "id") ?? "";
        private static string? MasterOf(JsonElement e) => GraphEvents.Str(e, "seriesMasterId") is { Length: > 0 } m ? m : null;

        /// <summary>Le differenze possono portare solo alcuni campi: quello che serve si chiede per intero.</summary>
        private async Task<JsonElement?> Complete(JsonElement e, CancellationToken cancel) =>
            e.TryGetProperty("subject", out _) && e.TryGetProperty("isAllDay", out _) && e.TryGetProperty("start", out _) ? e : await _graph.GetAsync("me/events/" + GraphCalendar.Id(IdOf(e)), cancel).ConfigureAwait(false);

        private static string Signature(IEnumerable<JsonElement> items)
        {
            var text = string.Join("|", items.Select(i => IdOf(i) + GraphEvents.Str(i, "changeKey") + GraphEvents.Str(i, "start", "dateTime")).Order(StringComparer.Ordinal));
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
        }

        private RemoteSeries Series(JsonElement master, IReadOnlyList<JsonElement> instances, RemoteState window) =>
            new(IdOf(master), GraphEvents.Uid(GraphEvents.Str(master, "iCalUId")), instances.Count == 0 ? GraphEvents.Str(master, "changeKey") ?? "?" : Signature(instances), instances.Select(IdOf).ToList(),
                uid => GraphEvents.Build(uid, master, instances, window.WindowStart, window.WindowEnd, Zone));

        /// <summary>Un appuntamento che non si riesce a leggere non ferma gli altri.</summary>
        private bool Add(List<RemoteSeries> list, JsonElement master, IReadOnlyList<JsonElement> instances, RemoteState window)
        {
            var series = Series(master, instances, window);
            try { EventCodec.Parse(series.Build("x")); list.Add(series); return true; }
            catch (Exception ex) when (ex is not OperationCanceledException) { return false; }
        }

        private async Task ApplyAll(CalendarInfo calendar, List<JsonElement> items, RemoteState window, bool first, CancellationToken cancel)
        {
            // le pagine delle differenze possono ripetere un appuntamento: vale l'ultimo
            var last = new Dictionary<string, JsonElement>();
            foreach (var i in items) if (Removed(i)) last.Remove(IdOf(i)); else last[IdOf(i)] = i;
            var known = _store.Signatures(calendar.Id);
            var series = new List<RemoteSeries>();
            var same = new List<string>();
            foreach (var e in last.Values.Where(e => MasterOf(e) == null && GraphEvents.Str(e, "type") != "seriesMaster"))
                if (GraphEvents.Str(e, "changeKey") is { } key && known.GetValueOrDefault(IdOf(e)) == key) same.Add(IdOf(e));
                else if (await Complete(e, cancel).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } whole && !Add(series, whole, Array.Empty<JsonElement>(), window)) same.Add(IdOf(e));
            foreach (var group in last.Values.Where(e => MasterOf(e) != null).GroupBy(e => MasterOf(e)!))
            {
                var instances = group.ToList();
                if (known.TryGetValue(group.Key, out var signature) && signature != null && signature == Signature(instances)) { same.Add(group.Key); continue; }
                JsonElement? master = last.TryGetValue(group.Key, out var m) ? await Complete(m, cancel).ConfigureAwait(false) : await _graph.GetAsync("me/events/" + GraphCalendar.Id(group.Key), cancel).ConfigureAwait(false);
                if (master is not { ValueKind: JsonValueKind.Object } whole) continue;
                for (int i = 0; i < instances.Count; i++)
                    if (GraphEvents.Str(instances[i], "type") == "exception" && await Complete(instances[i], cancel).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } e) instances[i] = e;
                // illeggibile adesso: resta com'era, non è stato eliminato
                if (!Add(series, whole, instances, window)) same.Add(group.Key);
            }
            _store.ApplyRemote(calendar.Id, series, Array.Empty<string>(), window, same, first ? DateTimeOffset.UtcNow : null);
        }

        private async Task ApplyChanges(CalendarInfo calendar, List<JsonElement> changes, RemoteState window, CancellationToken cancel)
        {
            var again = new HashSet<string>();
            foreach (var e in changes)
            {
                var id = IdOf(e);
                var owner = MasterOf(e) ?? _store.MasterOf(calendar.Id, id);
                // "tolto" può voler dire solo fuori dal periodo: rileggendolo si sa se c'è ancora
                if (!Removed(e)) again.Add(owner ?? id);
                else if (owner != null) again.Add(owner);
            }
            await Reread(calendar, again, Array.Empty<string>(), window, cancel).ConfigureAwait(false);
        }

        /// <summary>Rilegge per intero alcune serie: è più sicuro che ricomporle dalle differenze.</summary>
        private async Task Reread(CalendarInfo calendar, IReadOnlyCollection<string> ids, IEnumerable<string> gone, RemoteState window, CancellationToken cancel)
        {
            var series = new List<RemoteSeries>();
            var removed = gone.ToHashSet();
            foreach (var id in ids)
            {
                if (await _graph.GetAsync("me/events/" + GraphCalendar.Id(id), cancel).ConfigureAwait(false) is not { ValueKind: JsonValueKind.Object } master) { removed.Add(id); continue; }
                var instances = GraphEvents.Str(master, "type") == "seriesMaster" ? await Instances(id, window.WindowStart, window.WindowEnd, cancel).ConfigureAwait(false) : new List<JsonElement>();
                Add(series, master, instances, window);
            }
            if (series.Count > 0 || removed.Count > 0) _store.ApplyRemote(calendar.Id, series, removed);
        }

        private async Task<List<JsonElement>> Instances(string id, DateTime from, DateTime to, CancellationToken cancel) =>
            (await _graph.ListAsync($"me/events/{GraphCalendar.Id(id)}/instances?{Range(from, to)}&$top=200", cancel).ConfigureAwait(false)).Items;

        /// <summary>Quelli mandati adesso, o arrivati mentre c'era una modifica in sospeso.</summary>
        private async Task Refresh(CalendarInfo calendar, RemoteState window, CancellationToken cancel)
        {
            var waiting = _store.Pending(_account).Where(p => p.Calendar.Id == calendar.Id).Select(p => p.RemoteId).ToHashSet();
            var ids = _store.Signatures(calendar.Id).Where(s => s.Value == null && !waiting.Contains(s.Key)).Select(s => s.Key).ToList();
            if (ids.Count > 0) await Reread(calendar, ids, Array.Empty<string>(), window, cancel).ConfigureAwait(false);
        }

        // ---- Invio ---------------------------------------------------------------------------------------

        /// <summary>L'errore di una sola modifica, che riproverà, non ferma le altre e la lettura.</summary>
        private async Task<GraphBusyException?> PushAll(List<SyncNotice> notices, CancellationToken cancel)
        {
            // più giri: una serie nuova con volte cambiate si crea prima e si completa dopo
            GraphBusyException? failed = null;
            for (int round = 0; round < 4 && failed == null; round++)
            {
                var all = _store.Pending(_account);
                if (all.Count == 0) break;
                foreach (var change in all)
                {
                    // spostato in un altro calendario: si toglie da qui solo quando di là c'è
                    if (change.Current == null && _store.Pending(_account).Any(p => p.Uid == change.Uid && p.Base == null && p.Current != null)) continue;
                    var title = TitleOf(change.Current ?? change.Base);
                    try { await Push(change, title, notices, cancel).ConfigureAwait(false); }
                    catch (GraphBusyException ex) when (!ex.Everything) { failed = ex; }
                    catch (Exception ex) when (ex is NotSupportedException or GraphException { Status: not HttpStatusCode.Unauthorized })
                    {
                        // vietato tutto l'account (permesso tolto) o solo questa modifica? Nel primo caso le modifiche aspettano
                        if (ex is GraphException { Status: HttpStatusCode.Forbidden }) await _graph.GetAsync("me/calendars?$top=1", cancel).ConfigureAwait(false);
                        if (ex is GraphException { Status: HttpStatusCode.Conflict } && change.RemoteId == null)
                        {
                            // già creato da un tentativo di cui si è persa la risposta: arriva rileggendo il calendario
                            _store.DropPending(change);
                            _store.SetState(change.Calendar.Id, _store.State(change.Calendar.Id) with { DeltaLink = null, WindowStart = DateTime.UnixEpoch });
                        }
                        else if (change.RemoteId == null && change.Current != null) notices.Add(new SyncNotice(SyncNoticeKind.KeptLocally, title, _store.KeepLocally(change)));
                        else { _store.DropPending(change); notices.Add(new SyncNotice(SyncNoticeKind.Refused, title, ex is GraphException ? ex.Message : "")); }
                    }
                }
            }
            return failed;
        }

        private bool Touched(string id, JsonElement remote, CalendarEvent known) =>
            !(_sent.TryGetValue(id, out var key) && key == GraphEvents.Str(remote, "changeKey")) && Differs(GraphEvents.Single(remote, Zone), known);

        private void Sent(string id, JsonElement? answer)
        {
            if (answer is { ValueKind: JsonValueKind.Object } e && GraphEvents.Str(e, "changeKey") is { } key) _sent[id] = key; else _sent.Remove(id);
        }

        private static string TitleOf(string? ics)
        {
            try { return ics == null ? "" : EventCodec.OneLine(EventCodec.Master(EventCodec.Parse(ics)).Summary); } catch (Exception) { return ""; }
        }

        private static Dictionary<string, CalendarEvent> Exceptions(Ical.Net.Calendar c) =>
            c.Events.Where(e => e.RecurrenceIdentifier != null).GroupBy(e => EventCodec.KeyOf(e.RecurrenceIdentifier!.StartTime)).ToDictionary(g => g.Key, g => g.First());

        private static HashSet<string> TakenOut(CalendarEvent master) => master.ExceptionDates.GetAllDates().Select(EventCodec.KeyOf).ToHashSet();

        /// <summary>Eliminarlo online non si può disfare: riguarda altre persone.</summary>
        private static bool Shared(CalendarEvent e) => e.Properties.Any(p => p.Name is EventCodec.ResponseProperty or EventCodec.InviteesProperty);

        private async Task Push(PendingChange change, string title, List<SyncNotice> notices, CancellationToken cancel)
        {
            var id = change.RemoteId;
            if (change.Current == null)
            {
                if (id == null) { _store.FinishPush(change, null); return; }
                if (await _graph.GetAsync("me/events/" + GraphCalendar.Id(id), cancel).ConfigureAwait(false) is { ValueKind: JsonValueKind.Object } there)
                {
                    var was = change.Base == null ? null : EventCodec.Master(EventCodec.Parse(change.Base));
                    if (was != null && Touched(id, there, was)) { _store.DropPending(change); notices.Add(new SyncNotice(SyncNoticeKind.Conflict, title)); return; }
                    await _graph.SendAsync(HttpMethod.Delete, "me/events/" + GraphCalendar.Id(id), null, cancel).ConfigureAwait(false);
                    if (was != null && Shared(was)) _store.Forget(change.Uid);
                }
                _store.FinishPush(change, null);
                return;
            }

            var calendar = EventCodec.Parse(change.Current);
            var master = EventCodec.Master(calendar);
            if (id == null)
            {
                var body = GraphEvents.Changes(master, null, master.RecurrenceRule != null, Zone);
                body["transactionId"] = change.Token;
                var made = await _graph.SendAsync(HttpMethod.Post, $"me/calendars/{GraphCalendar.Id(change.Calendar.RemoteId!)}/events", body, cancel).ConfigureAwait(false);
                if (made is not { ValueKind: JsonValueKind.Object } created || IdOf(created).Length == 0) throw new GraphException(HttpStatusCode.NotFound, "NotFound", "The calendar is not available.");
                Sent(IdOf(created), created);
                // le volte cambiate o tolte si mandano dopo, come una modifica
                var plain = change.Current;
                if (calendar.Events.Count > 1 || TakenOut(master).Count > 0)
                {
                    foreach (var e in calendar.Events.Where(e => e.RecurrenceIdentifier != null).ToList()) calendar.Events.Remove(e);
                    master.ExceptionDates.Clear();
                    plain = EventCodec.Write(calendar);
                }
                _store.FinishPush(change with { Current = plain }, IdOf(created));
                return;
            }

            if (await _graph.GetAsync("me/events/" + GraphCalendar.Id(id), cancel).ConfigureAwait(false) is not { ValueKind: JsonValueKind.Object } remote)
            {
                _store.DropPending(change);
                _store.ApplyRemote(change.Calendar.Id, Array.Empty<RemoteSeries>(), new[] { id });
                notices.Add(new SyncNotice(SyncNoticeKind.Gone, title));
                return;
            }
            var before = EventCodec.Parse(change.Base ?? change.Current);
            var old = EventCodec.Master(before);
            if (Touched(id, remote, old)) { _store.DropPending(change); notices.Add(new SyncNotice(SyncNoticeKind.Conflict, title)); return; }
            bool newRule = GraphEvents.RuleKey(master, Zone) != GraphEvents.RuleKey(old, Zone);
            var patch = GraphEvents.Changes(master, GraphEvents.FieldsOf(old), newRule, Zone);
            // la serie resta con il fuso che ha: Microsoft rifà le volte, quindi quelle cambiate a mano si rimandano tutte
            bool reset = patch.ContainsKey("start") || patch.ContainsKey("recurrence");
            if (patch.Count > 0)
            {
                var answer = await _graph.SendAsync(HttpMethod.Patch, "me/events/" + GraphCalendar.Id(id), patch, cancel).ConfigureAwait(false);
                if (answer == null) throw new GraphException(HttpStatusCode.NotFound, "NotFound", "");
                Sent(id, answer);
            }
            if (EventCodec.IsRecurring(calendar)) await PushInstances(id, calendar, before, reset, title, change.Uid, notices, cancel).ConfigureAwait(false);
            _store.FinishPush(change, id);
        }

        private bool Differs(CalendarEvent remote, CalendarEvent known) =>
            GraphEvents.FieldsOf(remote) != GraphEvents.FieldsOf(known) || // una serie scritta volta per volta non ha una regola da confrontare
            !known.RecurrenceDates.GetAllDates().Any() && GraphEvents.RuleKey(remote, Zone) != GraphEvents.RuleKey(known, Zone);

        private async Task PushInstances(string id, Ical.Net.Calendar now, Ical.Net.Calendar before, bool reset, string title, string uid, List<SyncNotice> notices, CancellationToken cancel)
        {
            var (master, old) = (EventCodec.Master(now), EventCodec.Master(before));
            var (wanted, had) = (Exceptions(now), Exceptions(before));
            var (taken, takenBefore) = (TakenOut(master), TakenOut(old));
            var take = reset ? taken : taken.Except(takenBefore).ToHashSet();
            // cosa deve mostrare ogni volta, e cosa mostrava
            var set = new Dictionary<string, (CalendarEvent? Event, GraphEvents.Fields? Before)>();
            foreach (var (key, e) in wanted)
            {
                var was = reset ? null : had.TryGetValue(key, out var h) ? GraphEvents.FieldsOf(h) : GraphEvents.Planned(old, key);
                if (reset || GraphEvents.FieldsOf(e) != was) set[key] = (e, was);
            }
            if (!reset)
                foreach (var (key, h) in had.Where(h => !wanted.ContainsKey(h.Key) && !taken.Contains(h.Key))) set[key] = (null, GraphEvents.FieldsOf(h));
            if (take.Count == 0 && set.Count == 0) return;

            var today = DateTime.UtcNow.Date;
            DateTime Day(string key) => DateTime.ParseExact(key[..8], "yyyyMMdd", CultureInfo.InvariantCulture);
            var days = take.Concat(set.Keys).Select(Day).Where(d => d > today.AddYears(-3) && d < today.AddYears(4)).ToList();
            if (days.Count == 0) return;
            var instances = new Dictionary<string, JsonElement>();
            foreach (var i in await Instances(id, days.Min().AddDays(-2), days.Max().AddDays(3), cancel).ConfigureAwait(false)) instances[GraphEvents.KeyOf(i, GraphEvents.IsAllDay(i) || !master.Start!.HasTime)] = i;
            foreach (var key in take)
                if (instances.TryGetValue(key, out var i))
                {
                    await _graph.SendAsync(HttpMethod.Delete, "me/events/" + GraphCalendar.Id(IdOf(i)), null, cancel).ConfigureAwait(false);
                    // una volta tolta online non si può rimettere
                    _store.Forget(uid);
                }
            foreach (var (key, (e, was)) in set)
            {
                if (!instances.TryGetValue(key, out var i)) { notices.Add(new SyncNotice(SyncNoticeKind.Gone, title)); continue; }
                var online = GraphEvents.FieldsOf(GraphEvents.Single(i, Zone));
                // già com'è voluta: un tentativo di prima era arrivato
                var target = e != null ? GraphEvents.FieldsOf(e) : GraphEvents.Planned(master, key);
                if (online == target) continue;
                if (was != null && online != was) { notices.Add(new SyncNotice(SyncNoticeKind.Conflict, title)); continue; }
                var body = GraphEvents.Changes(e ?? AtKey(master, key), online, false, Zone);
                if (body.Count > 0) await _graph.SendAsync(HttpMethod.Patch, "me/events/" + GraphCalendar.Id(IdOf(i)), body, cancel).ConfigureAwait(false);
            }
        }

        /// <summary>La volta come la vuole la serie, senza modifiche.</summary>
        private static CalendarEvent AtKey(CalendarEvent master, string key)
        {
            var holder = new Ical.Net.Calendar();
            holder.Events.Add(master);
            var e = EventCodec.Master(EventCodec.Parse(EventCodec.Write(holder)));
            var length = EventCodec.EndOf(master).Value - master.Start!.Value;
            e.RecurrenceRule = null;
            e.ExceptionDates.Clear();
            var start = EventCodec.FromKey(key, master.Start);
            e.Start = start;
            e.DtEnd = start.HasTime ? new Ical.Net.DataTypes.CalDateTime(start.Value + length, start.TzId, true) : start.AddDays((int)length.TotalDays);
            return e;
        }

        // ---- Inviti --------------------------------------------------------------------------------------

        /// <summary>
        /// Risponde a un invito nel calendario online; la mail all'organizzatore la manda Microsoft. False se l'invito
        /// lì non c'è (allora si risponde per posta).
        /// </summary>
        public async Task<bool> RespondAsync(Invitation invitation, InviteResponse response, bool sendReply, CancellationToken cancel)
        {
            await _one.WaitAsync(cancel).ConfigureAwait(false);
            try
            {
                var series = _store.RemoteIdOf(_account, invitation.Uid);
                if (series == null)
                {
                    foreach (var uid in new[] { invitation.Uid, GraphEvents.Wrapped(invitation.Uid) })
                    {
                        var filter = Uri.EscapeDataString("iCalUId eq '" + uid.Replace("'", "''") + "'");
                        var (found, _) = await _graph.ListAsync("me/events?$filter=" + filter, cancel).ConfigureAwait(false);
                        if (found.Count == 0) continue;
                        series = MasterOf(found[0]) ?? IdOf(found[0]);
                        break;
                    }
                }
                if (series is not { Length: > 0 }) return false;
                var targets = new List<string>();
                if (invitation.Keys is { } keys)
                {
                    var day = invitation.Item.Start.Date;
                    var around = keys.Select(k => DateTime.ParseExact(k[..8], "yyyyMMdd", CultureInfo.InvariantCulture)).Append(day).ToList();
                    foreach (var i in await Instances(series, around.Min().AddDays(-2), around.Max().AddDays(3), cancel).ConfigureAwait(false))
                        if (keys.Contains(GraphEvents.KeyOf(i, invitation.Item.AllDay))) targets.Add(IdOf(i));
                }
                else targets.Add(series);
                if (targets.Count == 0) return false;
                var action = response switch { InviteResponse.Accepted => "accept", InviteResponse.Tentative => "tentativelyAccept", InviteResponse.Declined => "decline", _ => throw new ArgumentException(null, nameof(response)) };
                foreach (var id in targets)
                    if (await _graph.SendAsync(HttpMethod.Post, $"me/events/{GraphCalendar.Id(id)}/{action}", new JsonObject { ["sendResponse"] = sendReply }, cancel).ConfigureAwait(false) == null) return false;

                // la risposta è partita: se rileggere non riesce ci pensa la prossima sincronizzazione
                try
                {
                    foreach (var calendar in _store.Calendars().Where(c => c.AccountId == _account && (_store.MasterOf(c.Id, series) != null || c.IsDefault)))
                    {
                        if (response == InviteResponse.Declined && invitation.Keys == null) _store.ApplyRemote(calendar.Id, Array.Empty<RemoteSeries>(), new[] { series });
                        else if (_store.MasterOf(calendar.Id, series) != null || calendar.IsDefault && _store.RemoteIdOf(_account, invitation.Uid) == null)
                            await Reread(calendar, new[] { series }, Array.Empty<string>(), _store.State(calendar.Id) is { Synced: var s } state && s > DateTime.UnixEpoch ? state : new RemoteState(null, DateTime.UtcNow.AddYears(-1), DateTime.UtcNow.AddYears(2), default), cancel).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is GraphException or GraphBusyException or HttpRequestException) { }
                _store.DropCopies(invitation.Uid);
                return true;
            }
            finally { _one.Release(); }
        }
    }
}

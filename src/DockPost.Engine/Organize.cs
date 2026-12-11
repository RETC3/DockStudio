using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace DockPost.Engine
{
    /// <summary>Scadenza di "Completa" (contrassegno per completamento), come nei programmi di posta più diffusi.</summary>
    public enum FollowUp { Today, Tomorrow, ThisWeek, NextWeek, NoDate, Complete, Clear }

    /// <summary>Cosa fa un'azione di una regola o di un'azione rapida.</summary>
    public enum MailActionKind
    {
        MoveTo,
        Archive,
        Delete,
        Junk,
        MarkRead,
        MarkUnread,
        Flag,
        Complete,
        Unflag,
        Category,
        ClearCategories,
        // solo nelle azioni rapide: aprono la scrittura
        Reply,
        ReplyAll,
        Forward,
        NewMessage,
    }

    /// <summary>Un passo di una regola o di un'azione rapida.</summary>
    public sealed class MailAction
    {
        public MailActionKind Kind { get; set; }
        /// <summary>Cartella di destinazione (Sposta): account e percorso sul server.</summary>
        public string? AccountId { get; set; }
        public string? FolderPath { get; set; }
        /// <summary>Nome della categoria (Categoria).</summary>
        public string? Category { get; set; }
        /// <summary>Destinatari (Inoltra, Nuovo messaggio).</summary>
        public string? Address { get; set; }

        public MailAction Clone() => (MailAction)MemberwiseClone();

        /// <summary>Le azioni che aprono la scrittura: in una regola automatica non hanno senso.</summary>
        public bool Composes => Kind is MailActionKind.Reply or MailActionKind.ReplyAll or MailActionKind.Forward or MailActionKind.NewMessage;

        /// <summary>Le azioni dopo cui il messaggio non è più nella cartella.</summary>
        public bool Removes => Kind is MailActionKind.MoveTo or MailActionKind.Archive or MailActionKind.Delete or MailActionKind.Junk;
    }

    /// <summary>Su cosa guarda una condizione di regola.</summary>
    public enum RuleField { From, ToOrCc, Subject, SubjectOrPreview, HasAttachment, Importance }

    public sealed class RuleCondition
    {
        public RuleField Field { get; set; }
        /// <summary>Testo da cercare (senza distinguere maiuscole e accenti); più testi separati da ";" valgono "uno qualsiasi".</summary>
        public string Value { get; set; } = "";

        public bool Matches(MessageRow row) => Field switch
        {
            RuleField.From => ContainsAny(row.FromName + " " + row.FromAddress, Value),
            RuleField.ToOrCc => ContainsAny(row.To + " " + row.Cc, Value),
            RuleField.Subject => ContainsAny(row.Subject, Value),
            RuleField.SubjectOrPreview => ContainsAny(row.Subject + " " + row.Preview, Value),
            RuleField.HasAttachment => row.HasAttachments,
            _ => false,
        };

        internal static bool ContainsAny(string text, string values)
        {
            var hay = Fold(text);
            return values.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Any(v => v.Length > 0 && hay.Contains(Fold(v), StringComparison.Ordinal));
        }

        /// <summary>Minuscole e senza accenti: "Fattura" trova "FATTURÀ".</summary>
        public static string Fold(string s)
        {
            var d = (s ?? "").ToLowerInvariant().Normalize(NormalizationForm.FormD);
            var sb = new StringBuilder(d.Length);
            foreach (var ch in d)
                if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
            return sb.ToString();
        }
    }

    /// <summary>Regola sulla posta in arrivo: condizioni (tutte o una qualsiasi), eccezioni e azioni.</summary>
    public sealed class MailRule
    {
        public string Name { get; set; } = "";
        public bool Enabled { get; set; } = true;
        /// <summary>true = tutte le condizioni; false = basta una.</summary>
        public bool MatchAll { get; set; } = true;
        public List<RuleCondition> Conditions { get; set; } = new();
        /// <summary>Se una di queste è vera la regola non si applica.</summary>
        public List<RuleCondition> Exceptions { get; set; } = new();
        public List<MailAction> Actions { get; set; } = new();
        /// <summary>Account a cui si applica (null = tutti).</summary>
        public string? AccountId { get; set; }
        /// <summary>Dopo questa regola non si guardano le successive.</summary>
        public bool StopProcessing { get; set; }

        public bool Matches(MessageRow row, string accountId)
        {
            if (!Enabled || Conditions.Count == 0 || Actions.Count == 0) return false;
            if (AccountId != null && AccountId != accountId) return false;
            bool hit = MatchAll ? Conditions.All(c => c.Matches(row)) : Conditions.Any(c => c.Matches(row));
            return hit && !Exceptions.Any(c => c.Matches(row));
        }

        public MailRule Clone() => new()
        {
            Name = Name, Enabled = Enabled, MatchAll = MatchAll, AccountId = AccountId, StopProcessing = StopProcessing,
            Conditions = Conditions.Select(c => new RuleCondition { Field = c.Field, Value = c.Value }).ToList(),
            Exceptions = Exceptions.Select(c => new RuleCondition { Field = c.Field, Value = c.Value }).ToList(),
            Actions = Actions.Select(a => a.Clone()).ToList(),
        };
    }

    /// <summary>Azione rapida: più passi su un messaggio con un clic.</summary>
    public sealed class QuickStep
    {
        public string Name { get; set; } = "";
        /// <summary>Icona (carattere di Segoe MDL2 Assets); vuota = quella del primo passo.</summary>
        public string? Glyph { get; set; }
        public List<MailAction> Actions { get; set; } = new();

        public QuickStep Clone() => new() { Name = Name, Glyph = Glyph, Actions = Actions.Select(a => a.Clone()).ToList() };
    }

    /// <summary>Categoria colorata (nome e colore #RRGGBB).</summary>
    public sealed class MailCategory
    {
        public string Name { get; set; } = "";
        public string Color { get; set; } = "#1A73E8";
    }

    /// <summary>Conversazioni: messaggi collegati da Message-ID / In-Reply-To, e messaggi già contenuti nelle risposte.</summary>
    public static class Conversations
    {
        private static readonly string[] Prefixes = { "re:", "r:", "aw:", "fw:", "fwd:", "i:", "inoltra:", "rif:", "sv:", "tr:" };

        /// <summary>Oggetto senza "Re:", "I:", "Fwd:"… e spazi doppi, in minuscolo: lo stesso per tutta la conversazione.</summary>
        public static string Topic(string subject)
        {
            var s = (subject ?? "").Trim();
            while (true)
            {
                var lower = s.ToLowerInvariant();
                var found = Prefixes.FirstOrDefault(p => lower.StartsWith(p, StringComparison.Ordinal));
                if (found == null) break;
                s = s[found.Length..].TrimStart();
            }
            return string.Join(' ', s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        }

        /// <summary>
        /// I messaggi della conversazione di <paramref name="seed"/> tra <paramref name="candidates"/>: collegati da
        /// Message-ID e In-Reply-To (in tutte e due le direzioni, a catena), più le risposte con lo stesso argomento
        /// (oggetto senza prefissi) di cui manca il collegamento: un messaggio nuovo con lo stesso oggetto resta fuori.
        /// </summary>
        public static List<MessageRow> Members(MessageRow seed, IReadOnlyCollection<MessageRow> candidates)
        {
            var result = new Dictionary<long, MessageRow> { [seed.Id] = seed };
            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            void Note(MessageRow r)
            {
                if (r.MessageId is { Length: > 0 } m) ids.Add(m);
                if (r.InReplyTo is { Length: > 0 } p) ids.Add(p);
            }
            Note(seed);
            var topic = Topic(seed.Subject);
            bool changed = true;
            while (changed)
            {
                changed = false;
                foreach (var r in candidates)
                {
                    if (result.ContainsKey(r.Id)) continue;
                    bool linked = (r.MessageId is { Length: > 0 } m && ids.Contains(m)) || (r.InReplyTo is { Length: > 0 } p && ids.Contains(p));
                    bool sameTopic = topic.Length >= 3 && IsReply(r) && Topic(r.Subject) == topic;
                    if (!linked && !sameTopic) continue;
                    result[r.Id] = r;
                    Note(r);
                    changed = true;
                }
            }
            return result.Values.OrderBy(r => r.Date).ToList();
        }

        /// <summary>
        /// Divide i messaggi in conversazioni (Mostra come conversazioni): stessi collegamenti di <see cref="Members"/>,
        /// cioè Message-ID / In-Reply-To a catena e risposte con lo stesso argomento. L'ordine delle conversazioni è
        /// quello in cui compare il loro primo messaggio in <paramref name="rows"/>; dentro, dal più recente.
        /// </summary>
        public static List<List<MessageRow>> Threads(IReadOnlyList<MessageRow> rows)
        {
            var parent = new int[rows.Count];
            for (int i = 0; i < parent.Length; i++) parent[i] = i;
            int Find(int i) { while (parent[i] != i) i = parent[i] = parent[parent[i]]; return i; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[Math.Max(a, b)] = Math.Min(a, b); }

            var byId = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var byTopic = new Dictionary<string, int>();
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].MessageId is { Length: > 0 } m)
                {
                    if (byId.TryGetValue(m, out var j)) Union(i, j); else byId[m] = i;
                }
            }
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].InReplyTo is { Length: > 0 } p)
                {
                    if (byId.TryGetValue(p, out var j)) Union(i, j); else byId[p] = i;
                }
            }
            // argomento: un messaggio "nuovo" apre la conversazione, le risposte con lo stesso argomento ci entrano
            for (int i = 0; i < rows.Count; i++)
            {
                var topic = Topic(rows[i].Subject);
                if (topic.Length < 3) continue;
                if (byTopic.TryGetValue(topic, out var j))
                {
                    if (IsReply(rows[i]) || IsReply(rows[j])) Union(i, j);
                }
                else byTopic[topic] = i;
            }

            var groups = new Dictionary<int, List<MessageRow>>();
            var order = new List<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                int root = Find(i);
                if (!groups.TryGetValue(root, out var list)) { groups[root] = list = new List<MessageRow>(); order.Add(root); }
                list.Add(rows[i]);
            }
            return order.Select(root => groups[root].OrderByDescending(r => r.Date).ToList()).ToList();
        }

        public static bool IsReply(MessageRow r)
        {
            if (r.InReplyTo is { Length: > 0 }) return true;
            var lower = (r.Subject ?? "").TrimStart().ToLowerInvariant();
            return Prefixes.Any(p => lower.StartsWith(p, StringComparison.Ordinal));
        }

        /// <summary>Testo per il confronto: senza i "&gt;" delle citazioni, spazi uniti, minuscolo.</summary>
        public static string Comparable(string text)
        {
            var sb = new StringBuilder();
            foreach (var raw in (text ?? "").Replace("\r\n", "\n").Split('\n'))
            {
                var line = raw.TrimStart();
                while (line.StartsWith('>')) line = line[1..].TrimStart();
                sb.Append(line).Append(' ');
            }
            return string.Join(' ', sb.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)).ToLowerInvariant();
        }

        /// <summary>
        /// Il testo di un messaggio è già tutto dentro una risposta successiva (citato sotto)? Allora "Pulisci" lo
        /// può togliere senza perdere nulla. Testi troppo corti non contano: potrebbero esserci per caso.
        /// </summary>
        public static bool IsContained(string earlierText, string laterText)
        {
            var a = Comparable(earlierText);
            var b = Comparable(laterText);
            return a.Length >= 20 && b.Length > a.Length && b.Contains(a, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Posta in arrivo evidenziata: divide la Posta in arrivo in Evidenziata (le persone) e Altro (newsletter,
    /// notifiche, mittenti automatici). Contano prima le scelte fatte a mano per un mittente, poi i messaggi
    /// contrassegnati o a cui hai risposto, poi le persone a cui hai scritto; gli indirizzi automatici vanno in Altro.
    /// </summary>
    public static class FocusedInbox
    {
        private static readonly string[] Automatic =
        {
            "noreply", "no-reply", "no_reply", "donotreply", "do-not-reply", "newsletter", "news", "notifica", "notifiche", "notification",
            "notify", "mailer", "marketing", "promo", "offerte", "offers", "digest", "updates", "aggiornamenti", "alert", "alerts",
            "bounce", "info", "comunicazioni", "mailing",
        };

        /// <summary>Un indirizzo che manda posta in automatico (newsletter, notifiche, noreply).</summary>
        public static bool IsAutomatic(string? address)
        {
            if (string.IsNullOrWhiteSpace(address)) return false;
            var local = address.Split('@')[0].ToLowerInvariant();
            // le parole del nome prima della @ (news.it-team → news, it, team); le parole lunghe valgono anche attaccate
            var parts = local.Split('.', '-', '_', '+');
            return Automatic.Any(word => parts.Contains(word) || (word.Length >= 6 && local.Contains(word)))
                   || local.Contains("noreply") || local == "mailer-daemon";
        }

        public static bool IsFocused(MessageRow row, ISet<string> correspondents, ICollection<string>? alwaysFocused = null, ICollection<string>? alwaysOther = null)
        {
            var address = row.FromAddress?.Trim() ?? "";
            if (alwaysOther != null && alwaysOther.Contains(address, StringComparer.OrdinalIgnoreCase)) return false;
            if (alwaysFocused != null && alwaysFocused.Contains(address, StringComparer.OrdinalIgnoreCase)) return true;
            if (row.Flagged || row.Answered || (row.Due != null && !row.Completed)) return true;
            if (correspondents.Contains(address)) return true;
            return !IsAutomatic(address);
        }
    }
}

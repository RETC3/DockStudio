using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using DockPost.Engine;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>Più messaggi scelti insieme: Maiusc+clic per un intervallo, Ctrl+clic per aggiungerne o toglierne uno.</summary>
    public sealed partial class MainWindow
    {
        /// <summary>I messaggi scelti quando sono più di uno: servono a ritrovarli quando l'elenco si ricarica.</summary>
        private readonly List<(long Id, int Depth)> _many = new();

        /// <summary>Tutti i messaggi scelti, nell'ordine dell'elenco e senza ripetizioni.</summary>
        internal IReadOnlyList<MessageRow> SelectedRows
        {
            get
            {
                if (_selected is not { } row) return Array.Empty<MessageRow>();
                var entries = SelectedEntries();
                return entries.Count > 1 ? entries.Select(e => e.Row).DistinctBy(r => r.Id).ToList() : new[] { row };
            }
        }

        /// <summary>Il messaggio scelto, se è uno solo: per rispondere, inoltrare, aprire, stampare.</summary>
        private MessageRow? One => SelectedRows.Count == 1 ? _selected : null;

        private List<MessageEntry> SelectedEntries() =>
            _messages.Selection.SelectedIndexes.OrderBy(i => i).Select(EntryAt).OfType<MessageEntry>().ToList();

        private ListEntry? EntryAt(int index) =>
            _messages.ItemsSource is IList<ListEntry> items && index >= 0 && index < items.Count ? items[index] : null;

        /// <summary>Il primo messaggio scelto, dall'alto: da lì si riparte dopo averli tolti.</summary>
        private int FirstSelectedIndex => _messages.Selection.SelectedIndexes.Where(i => EntryAt(i) is MessageEntry).DefaultIfEmpty(_messages.SelectedIndex).Min();

        /// <summary>
        /// Più righe scelte: le intestazioni dei gruppi restano fuori, e al posto del messaggio si legge quanti sono
        /// (così non si segnano come letti). False se la riga scelta è una sola.
        /// </summary>
        private bool ShowMany()
        {
            var indexes = _messages.Selection.SelectedIndexes.ToList();
            if (indexes.Count > 1)
            {
                _reloadingList = true;
                try { foreach (var i in indexes.Where(i => EntryAt(i) is GroupEntry)) _messages.Selection.Deselect(i); }
                finally { _reloadingList = false; }
            }
            var entries = SelectedEntries();
            _many.Clear();
            if (entries.Count < 2) return false;
            _many.AddRange(entries.Select(e => (e.Row.Id, e.Depth)));
            _selected = entries[0].Row;
            _shownId = null;
            _openCancel?.Cancel();
            UpdateButtons();
            if (_composer == null) _reading.ShowPlaceholder(F("list.selected", SelectedRows.Count));
            return true;
        }

        /// <summary>Dopo il ricaricamento dell'elenco rimette la scelta di più messaggi; false se non ce n'è più di uno.</summary>
        private bool RestoreMany(IReadOnlyList<ListEntry> entries)
        {
            var wanted = _many.ToHashSet();
            var found = Enumerable.Range(0, entries.Count).Where(i => entries[i] is MessageEntry m && wanted.Contains((m.Row.Id, m.Depth))).ToList();
            if (found.Count < 2) { _many.Clear(); return false; }
            _reloadingList = true;
            try
            {
                _messages.Selection.BeginBatchUpdate();
                try
                {
                    _messages.Selection.Clear();
                    foreach (var i in found) _messages.Selection.Select(i);
                }
                finally { _messages.Selection.EndBatchUpdate(); }
            }
            finally { _reloadingList = false; }
            ShowMany();
            return true;
        }

        /// <summary>Rimette il punto da cui parte Maiusc+clic, che si perde ricaricando l'elenco.</summary>
        private void RestoreAnchor(MessageEntry? anchor, IReadOnlyList<ListEntry> entries)
        {
            if (anchor == null) return;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i] is MessageEntry m && m.Row.Id == anchor.Row.Id && m.Depth == anchor.Depth) { _messages.Selection.AnchorIndex = i; return; }
        }

        /// <summary>Dopo aver tolto i messaggi scelti dalla cartella si passa a quello che segue.</summary>
        private void AfterRemoval(int index)
        {
            // l'elenco si ricarica subito: con quello vecchio si sceglierebbe il messaggio appena tolto
            LoadMessages(keepSelection: false);
            SelectNear(index);
        }

        /// <summary>Letto o da leggere: se tra i messaggi scelti ce n'è uno da leggere diventano tutti letti.</summary>
        private async Task ToggleReadSelected()
        {
            var rows = SelectedRows;
            if (rows.Count == 0) return;
            bool seen = rows.Any(r => !r.Seen);
            await Run(() => _mail.SetFlagsAsync(rows, seen, null));
        }

        /// <summary>
        /// Clic sul simbolo a sinistra di un messaggio: letto o da leggere, senza sceglierlo. In una conversazione vale
        /// per tutti i suoi messaggi.
        /// </summary>
        private async Task ToggleReadEntry(MessageEntry entry)
        {
            var rows = entry.IsThread ? entry.Members! : new[] { entry.Row };
            bool seen = rows.Any(r => !r.Seen);
            await Run(() => _mail.SetFlagsAsync(rows.Where(r => r.Seen != seen).ToList(), seen, null));
        }

        private async Task MarkSelected(bool seen)
        {
            if (SelectedRows is { Count: > 0 } rows) await Run(() => _mail.SetFlagsAsync(rows, seen, null));
        }

        internal ListBox MessagesForChecks => _messages;
        internal Task DeleteSelectedForChecks() => DeleteSelected(false);
        internal Task ToggleReadForChecks() => ToggleReadSelected();
    }
}

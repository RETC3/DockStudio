using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DockPost.Engine;
using DockPost.Platform;
using static DockPost.Text;
using UiTextBlock = Avalonia.Controls.TextBlock;

namespace DockPost.Views
{
    /// <summary>
    /// I campi A, Cc e Ccn di un messaggio: sposta i destinatari dall'uno all'altro, li riordina, li copia in un altro
    /// messaggio aperto (trascinandoli sulla sua finestra) e tiene i passi da annullare.
    /// </summary>
    internal sealed class RecipientGroup
    {
        /// <summary>I messaggi in scrittura visibili in questo momento.</summary>
        private static readonly List<RecipientGroup> Open = new();

        private readonly RecipientField _bcc;
        private readonly Func<bool> _bccShown;
        private readonly Action<bool> _showBcc;
        private bool _bccOpened;

        public RecipientGroup(RecipientField to, RecipientField cc, RecipientField bcc, Func<bool> bccShown, Action<bool> showBcc)
        {
            (_bcc, _bccShown, _showBcc) = (bcc, bccShown, showBcc);
            Fields = new[] { to, cc, bcc };
            foreach (var f in Fields) f.Group = this;
            to.AttachedToVisualTree += (_, _) => { if (!Open.Contains(this)) Open.Add(this); };
            to.DetachedFromVisualTree += (_, _) => { Open.Remove(this); CancelDrag(); };
        }

        public IReadOnlyList<RecipientField> Fields { get; }
        private TopLevel? Top => TopLevel.GetTopLevel(Fields[0]);

        public void ClearOthers(RecipientField field)
        {
            foreach (var f in Fields.Where(f => f != field)) f.Select(null);
        }

        /// <summary>Sposta in un altro campo, o in un altro punto dello stesso; senza posizione vanno in fondo.</summary>
        public void Move(IReadOnlyList<RecipientField.Chip> chips, RecipientField from, RecipientField to, int? at = null)
        {
            if (chips.Count == 0 || from == to && at == null) return;
            if (to == _bcc && !_bccShown()) _showBcc(true);
            Change(() =>
            {
                int index = at ?? to.Chips.Count;
                // togliendoli dallo stesso campo, quelli dopo scalano
                if (from == to) index -= to.Chips.Take(index).Count(chips.Contains);
                from.Remove(chips);
                to.Insert(chips.Select(c => c.Person), index);
            });
            Choose(to, chips);
        }

        /// <summary>Copia qui destinatari di un altro messaggio.</summary>
        private void CopyHere(IReadOnlyList<RecipientField.Chip> chips, RecipientField to, int? at)
        {
            Change(() => to.Insert(chips.Select(c => c.Person), at ?? to.Chips.Count));
            (Top as Window)?.Activate();
            Choose(to, chips);
        }

        /// <summary>Restano scelti, così si possono spostare di nuovo.</summary>
        private void Choose(RecipientField field, IEnumerable<RecipientField.Chip> chips)
        {
            var addresses = chips.Select(c => c.Person.Address).ToHashSet(StringComparer.OrdinalIgnoreCase);
            field.Box.Focus();
            ClearOthers(field);
            field.Select(null);
            foreach (var chip in field.Chips.Where(c => addresses.Contains(c.Person.Address))) chip.Selected = true;
        }

        // ---- Annulla e ripeti -----------------------------------------------------------------------------

        private sealed record Step((Recipient[] People, string Text)[] Fields)
        {
            public bool SamePeople(Step other) => Fields.Zip(other.Fields).All(p => p.First.People.SequenceEqual(p.Second.People));
        }

        private readonly Stack<Step> _undo = new(), _redo = new();
        private bool _changing;

        // il separatore finale non si rimette: farebbe rinascere subito il destinatario appena annullato
        private Step Now() => new(Fields.Select(f => (f.People.ToArray(), (f.Box.Text ?? "").TrimEnd(' ', ',', ';'))).ToArray());

        /// <summary>Esegue una modifica ai destinatari come un passo solo da annullare.</summary>
        public void Change(Action action)
        {
            if (_changing) { action(); return; }
            var before = Now();
            _changing = true;
            try { action(); }
            finally { _changing = false; }
            if (before.SamePeople(Now())) return;
            _undo.Push(before);
            _redo.Clear();
            // da qui Ctrl+Z annulla prima questo, poi quello che era stato scritto prima
            foreach (var f in Fields) f.ForgetTyping();
        }

        public void ForgetRedo() => _redo.Clear();

        public bool Undo() => Go(_undo, _redo);
        public bool Redo() => Go(_redo, _undo);

        private bool Go(Stack<Step> from, Stack<Step> to)
        {
            if (from.Count == 0) return false;
            to.Push(Now());
            var step = from.Pop();
            _changing = true;
            try { for (int i = 0; i < Fields.Count; i++) Fields[i].Restore(step.Fields[i].People, step.Fields[i].Text); }
            finally { _changing = false; }
            if (step.Fields[2].People.Length > 0 && !_bccShown()) _showBcc(true);
            return true;
        }

        // ---- Trascinamento --------------------------------------------------------------------------------

        private sealed class DragState
        {
            public required RecipientField From;
            public required IReadOnlyList<RecipientField.Chip> Chips;
            public required TopLevel Top;
            public required Border Ghost;
            public required UiTextBlock Where;
            public Point At;
            /// <summary>Il messaggio sotto il puntatore: questo, uno in un'altra finestra, o nessuno.</summary>
            public RecipientGroup? Host;
            public RecipientField? Over;
            public int? Index;
        }

        private DragState? _drag;
        private DispatcherTimer? _timer;

        public bool Dragging => _drag != null;

        public void StartDrag(RecipientField.Chip chip, RecipientField from, Point at)
        {
            if (Top is not { } top) return;
            var chips = from.Selected;
            var (ghost, where) = MainWindow.DragCard(Icons.Contact, chips.Count > 1 ? F("recipient.many", chips.Count) : chip.Person.Display);
            _drag = new DragState { From = from, Chips = chips, Top = top, Ghost = ghost, Where = where };
            top.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
            _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input, (_, _) => ScrollNearEdge());
            _timer.Start();
            DragTo(at);
        }

        private void OnKey(object? sender, KeyEventArgs e)
        {
            if (e.Key != Key.Escape) return;
            CancelDrag();
            e.Handled = true;
        }

        /// <summary>Il messaggio sotto il puntatore e il punto nella sua finestra.</summary>
        private (RecipientGroup? Group, Point At) GroupAt(DragState drag, Point at)
        {
            var screen = drag.Top.PointToScreen(at);
            var tops = Open.Select(g => g.Top).OfType<TopLevel>().Distinct().ToList();
            var top = WindowUnder.At(screen, tops);
            // fuori da Windows non si sa cosa c'è sotto: resta la finestra di partenza
            if (top == null && WindowUnder.ForChecks == null && !OperatingSystem.IsWindows()) top = drag.Top;
            if (top == null) return (null, at);
            if (top == drag.Top) return (this, at);
            return (Open.FirstOrDefault(g => g.Top == top), top.PointToClient(screen));
        }

        /// <summary>Il campo sotto il puntatore, compreso il suo pulsante a sinistra; sul pulsante si va in fondo.</summary>
        private (RecipientField? Field, int? Index) FieldAt(Point at)
        {
            foreach (var f in Fields)
            {
                if (!f.IsEffectivelyVisible || f.TranslatePoint(default, Top!) is not { } p) continue;
                if (at.X < p.X - 76 || at.X > p.X + f.Bounds.Width || at.Y < p.Y - 3 || at.Y > p.Y + f.Bounds.Height + 3) continue;
                return (f, at.X < p.X ? null : f.IndexAt(at, Top!));
            }
            return (null, null);
        }

        /// <summary>Il Ccn di solito è nascosto: mentre si trascina qui sopra si vede, per poterci lasciare qualcuno.</summary>
        private void Enter()
        {
            _bccOpened = !_bccShown();
            if (_bccOpened) _showBcc(true);
        }

        private void Leave(bool keepBcc)
        {
            if (_bccOpened && !keepBcc) _showBcc(false);
            _bccOpened = false;
        }

        public void DragTo(Point at)
        {
            if (_drag is not { } drag) return;
            drag.At = at;
            var (host, inside) = GroupAt(drag, at);
            if (host != drag.Host)
            {
                drag.Host?.Leave(false);
                host?.Enter();
                drag.Host = host;
            }
            // il riquadro sta nella finestra sotto il puntatore
            var top = host?.Top ?? drag.Top;
            var layer = OverlayLayer.GetOverlayLayer(host?.Fields[0] ?? drag.From);
            if (drag.Ghost.Parent != layer)
            {
                (drag.Ghost.Parent as Panel)?.Children.Remove(drag.Ghost);
                layer?.Children.Add(drag.Ghost);
            }
            var (over, index) = host?.FieldAt(inside) ?? (null, null);
            if (over == drag.From && index == null) over = null;
            if (over != drag.Over) { drag.Over?.Highlight(false, null); drag.Over = over; }
            drag.Index = index;
            over?.Highlight(over != drag.From, index);
            drag.Where.Text = over == null ? T("recipient.dragHint") : over == drag.From ? T("recipient.reorder")
                : F(host == this ? "recipient.moveTo" : "recipient.copyTo", over.Label);
            MainWindow.PlaceDragCard(drag.Ghost, inside, top.Bounds.Size);
        }

        /// <summary>Tanti destinatari: vicino al bordo del campo l'elenco scorre.</summary>
        private void ScrollNearEdge()
        {
            if (_drag is { Over: { } over, Host: { } host } drag && over.ScrollNearEdge(GroupAt(drag, drag.At).At, host.Top!)) DragTo(drag.At);
        }

        public void Drop(Point at)
        {
            if (_drag == null) return;
            DragTo(at);
            var drag = _drag;
            End(drag.Over != null && drag.Over == drag.Host?._bcc);
            if (drag.Over is not { } to) return;
            if (drag.Host == this) Move(drag.Chips, drag.From, to, drag.Index);
            else drag.Host!.CopyHere(drag.Chips, to, drag.Index);
        }

        public void CancelDrag() => End(false);

        private void End(bool keepBcc)
        {
            if (_drag is not { } drag) return;
            _drag = null;
            _timer?.Stop();
            _timer = null;
            drag.Top.RemoveHandler(InputElement.KeyDownEvent, OnKey);
            (drag.Ghost.Parent as Panel)?.Children.Remove(drag.Ghost);
            drag.Over?.Highlight(false, null);
            drag.Host?.Leave(keepBcc);
        }
    }
}

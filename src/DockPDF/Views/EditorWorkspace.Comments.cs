using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using DockPDF.Engine;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>Un timbro da scegliere: il nome nel PDF e la chiave del testo.</summary>
    public sealed record StampChoice(string Name, string Key, Argb Color)
    {
        public string Label => T(Key);

        public static readonly IReadOnlyList<StampChoice> All = new[]
        {
            new StampChoice("Approved", "stamp.approved", Argb.FromRgb(0x2E, 0x7D, 0x32)),
            new StampChoice("NotApproved", "stamp.notApproved", Argb.FromRgb(0xC6, 0x28, 0x28)),
            new StampChoice("Draft", "stamp.draft", Argb.FromRgb(0x1E, 0x5A, 0xC8)),
            new StampChoice("Final", "stamp.final", Argb.FromRgb(0x2E, 0x7D, 0x32)),
            new StampChoice("Confidential", "stamp.confidential", Argb.FromRgb(0xC6, 0x28, 0x28)),
            new StampChoice("ForComment", "stamp.forComment", Argb.FromRgb(0x1E, 0x5A, 0xC8)),
            new StampChoice("Completed", "stamp.completed", Argb.FromRgb(0x2E, 0x7D, 0x32)),
            new StampChoice("Expired", "stamp.expired", Argb.FromRgb(0x6D, 0x4C, 0x41)),
        };
    }

    /// <summary>I commenti del documento: letti dal file, aggiunti, cambiati e scritti al salvataggio.</summary>
    public sealed partial class EditorWorkspace
    {
        /// <summary>Colore delle note adesive nuove.</summary>
        public static readonly Argb NoteColor = new(0xFFFFD54F);

        private IReadOnlyList<PdfComment> _originalComments = Array.Empty<PdfComment>();
        private Dictionary<string, PdfComment> _originalById = new();
        private readonly List<PdfComment> _comments = new();
        private readonly Dictionary<int, HashSet<int>> _hiddenAnnots = new();
        private bool _commentsHidden;
        private TextBox? _commentInline;
        private string? _commentInlineId;
        private StampChoice _stamp = StampChoice.All[0];

        public IReadOnlyList<PdfComment> Comments => _comments;
        public string? SelectedCommentId { get; private set; }
        public PdfComment? SelectedComment => SelectedCommentId == null ? null : _comments.FirstOrDefault(c => c.Id == SelectedCommentId);
        public bool CommentsHidden => _commentsHidden;
        public StampChoice Stamp => _stamp;
        public string? EditingCommentId => _commentInlineId;

        /// <summary>I commenti sono cambiati (aggiunti, tolti, modificati).</summary>
        public event Action? CommentsChanged;

        /// <summary>Il commento selezionato è cambiato.</summary>
        public event Action? CommentSelectionChanged;

        /// <summary>Si chiede di aprire il commento nel pannello (doppio clic, nota nuova).</summary>
        public event Action<string>? CommentOpened;

        /// <summary>Il nome scritto sui commenti nuovi.</summary>
        public static string Author
        {
            get
            {
                var name = App.Current != null ? App.Settings.CommentAuthor : "";
                return string.IsNullOrWhiteSpace(name) ? Environment.UserName : name.Trim();
            }
        }

        /// <summary>Quanti commenti sono stati aggiunti, cambiati o tolti dall'ultimo salvataggio.</summary>
        public int CommentChanges
        {
            get
            {
                int n = _comments.Count(c => !_originalById.TryGetValue(c.Id, out var o) || !Equals(o, c));
                var ids = _comments.Select(c => c.Id).ToHashSet();
                return n + _originalComments.Count(o => !ids.Contains(o.Id));
            }
        }

        private async Task LoadCommentsAsync(OpenedPdf opened)
        {
            try
            {
                _originalComments = await Task.Run(() => opened.Working != null ? PdfComments.Read(opened.Working, opened.File) : PdfComments.Read(opened.Path, opened.Password, opened.File));
            }
            catch (Exception)
            {
                _originalComments = Array.Empty<PdfComment>(); // commenti non leggibili: il documento si legge lo stesso
            }
            _originalById = _originalComments.ToDictionary(c => c.Id);
            _comments.Clear();
            _comments.AddRange(_originalComments);
            _hiddenAnnots.Clear();
            _commentsHidden = false;
            SelectedCommentId = null;
            CommentsChanged?.Invoke();
        }

        /// <summary>True se l'editor deve disegnare il commento (nuovo o cambiato); gli altri li disegna il PDF.</summary>
        internal bool DrawsComment(PdfComment c) =>
            !_commentsHidden && (!_originalById.TryGetValue(c.Id, out var o) || o.Source < 0 || !PdfComment.SameLook(o, c));

        // ---- Modifiche ----------------------------------------------------------------------------------

        public void AddComment(PdfComment comment, bool select = true)
        {
            PushUndo();
            _comments.Add(comment);
            if (select)
            {
                SelectedIndex = null;
                SelectedCommentId = comment.Id;
            }
            CommentsUpdated(comment.Page);
            if (select) CommentSelectionChanged?.Invoke();
        }

        /// <summary>Sostituisce il commento con lo stesso Id (con annullamento).</summary>
        public void UpdateComment(PdfComment comment, bool undo = true)
        {
            int i = _comments.FindIndex(c => c.Id == comment.Id);
            if (i < 0 || Equals(_comments[i], comment)) return;
            if (undo) PushUndo();
            int oldPage = _comments[i].Page;
            _comments[i] = comment;
            CommentsUpdated(oldPage, comment.Page);
        }

        /// <summary>Durante il trascinamento: cambia subito, l'annullamento si registra alla fine.</summary>
        internal void ReplaceCommentLive(PdfComment comment)
        {
            int i = _comments.FindIndex(c => c.Id == comment.Id);
            if (i < 0) return;
            _comments[i] = comment;
            SyncHiddenAnnotations();
            InvalidatePage(comment.Page);
        }

        internal void CommitCommentLive(PdfComment original)
        {
            int i = _comments.FindIndex(c => c.Id == original.Id);
            if (i < 0) return;
            var now = _comments[i];
            _comments[i] = original;
            PushUndo();
            _comments[i] = now;
            CommentsUpdated(now.Page);
        }

        public void DeleteComment(string id)
        {
            int i = _comments.FindIndex(c => c.Id == id);
            if (i < 0) return;
            if (_commentInlineId == id) CancelCommentEditor();
            PushUndo();
            int page = _comments[i].Page;
            _comments.RemoveAt(i);
            if (SelectedCommentId == id) SelectedCommentId = null;
            CommentsUpdated(page);
            CommentSelectionChanged?.Invoke();
        }

        public void SetCommentText(string id, string text)
        {
            if (_comments.FirstOrDefault(c => c.Id == id) is not { } c || c.Text == text) return;
            var changed = c with { Text = text, Date = DateTime.Now };
            if (c.Kind == CommentKind.FreeText) changed = changed with { Box = FitFreeText(changed) };
            UpdateComment(changed);
        }

        public void SetCommentStatus(string id, CommentStatus status)
        {
            if (_comments.FirstOrDefault(c => c.Id == id) is { } c && c.Status != status) UpdateComment(c with { Status = status });
        }

        public void AddReply(string id, string text)
        {
            if (string.IsNullOrWhiteSpace(text) || _comments.FirstOrDefault(c => c.Id == id) is not { } c) return;
            var reply = new CommentReply(PdfComment.NewId(), Author, DateTime.Now, text.Trim());
            UpdateComment(c with { Replies = c.Replies.Append(reply).ToList() });
        }

        public void SetReplyText(string id, string replyId, string text)
        {
            if (_comments.FirstOrDefault(c => c.Id == id) is not { } c) return;
            var replies = c.Replies.Select(r => r.Id == replyId && r.Text != text ? r with { Text = text, Date = DateTime.Now } : r).ToList();
            if (!replies.SequenceEqual(c.Replies)) UpdateComment(c with { Replies = replies });
        }

        public void DeleteReply(string id, string replyId)
        {
            if (_comments.FirstOrDefault(c => c.Id == id) is not { } c) return;
            UpdateComment(c with { Replies = c.Replies.Where(r => r.Id != replyId).ToList() });
        }

        /// <summary>Un commento sulla pagina corrente, scritto dalla casella in cima al pannello: una nota in alto a sinistra.</summary>
        public void AddPageComment(string text)
        {
            if (_file == null || string.IsNullOrWhiteSpace(text)) return;
            int page = Math.Clamp(_currentPage, 0, PageCount - 1);
            int existing = _comments.Count(c => c.Page == page && c.Kind == CommentKind.Note);
            var at = new PageRect(16, 16 + existing % 12 * 26, 20, 20);
            AddComment(NewComment(page, CommentKind.Note, at, NoteColor) with { Text = text.Trim() });
        }

        internal PdfComment NewComment(int page, CommentKind kind, PageRect box, Argb color) => new()
        {
            Id = PdfComment.NewId(),
            Page = page,
            Kind = kind,
            Box = box,
            Color = color,
            Author = Author,
            Date = DateTime.Now,
            Width = Style.StrokeWidth,
            FontSize = Style.FontSize,
        };

        /// <summary>Seleziona il commento (null: nessuno); con <paramref name="reveal"/> porta la sua pagina in vista.</summary>
        public void SelectComment(string? id, bool reveal = false)
        {
            if (SelectedCommentId == id && !reveal) return;
            var old = SelectedComment;
            SelectedCommentId = id;
            var c = SelectedComment;
            if (c != null)
            {
                SelectedIndex = null;
                Style = c.Kind switch
                {
                    CommentKind.Highlight => Style with { Highlight = c.Color },
                    CommentKind.FreeText => Style with { Color = c.Color, FontSize = c.FontSize },
                    CommentKind.Note or CommentKind.Stamp => Style,
                    CommentKind.Underline or CommentKind.StrikeOut or CommentKind.Squiggly => Style with { Color = c.Color },
                    _ => Style with { Color = c.Color, StrokeWidth = c.Width },
                };
                SyncStyleBar();
                if (reveal) GoToPage(c.Page, Math.Max(0, c.Box.Y - 60));
            }
            if (old != null) InvalidatePage(old.Page);
            if (c != null) InvalidatePage(c.Page);
            CommentSelectionChanged?.Invoke();
            UpdateState();
        }

        /// <summary>Apre il commento nel pannello (per scriverne il testo o rispondere).</summary>
        internal void OpenComment(string id)
        {
            SelectComment(id);
            CommentOpened?.Invoke(id);
        }

        private void RestyleComment(PdfComment c, EditStyle before, EditStyle style)
        {
            var changed = c.Kind switch
            {
                CommentKind.Highlight when style.Highlight != before.Highlight => c with { Color = style.Highlight },
                CommentKind.Highlight => c,
                CommentKind.Note => c,
                CommentKind.Stamp => c with { Color = style.Color },
                CommentKind.FreeText => c with { Color = style.Color, FontSize = style.FontSize },
                CommentKind.Underline or CommentKind.StrikeOut or CommentKind.Squiggly => c with { Color = style.Color },
                _ => c with { Color = style.Color, Width = style.StrokeWidth },
            };
            if (changed.Kind == CommentKind.FreeText && changed.FontSize != c.FontSize) changed = changed with { Box = FitFreeText(changed) };
            UpdateComment(changed);
        }

        /// <summary>Mostra o nasconde tutti i commenti (solo nella vista: il file non cambia).</summary>
        public void SetCommentsHidden(bool hidden)
        {
            if (_commentsHidden == hidden) return;
            _commentsHidden = hidden;
            if (hidden) SelectComment(null);
            CommentsUpdated();
        }

        /// <summary>Dopo ogni cambiamento: annotazioni nascoste nel PDF, pagine ridisegnate, pannello e titolo.</summary>
        private void CommentsUpdated(params int[] pages)
        {
            SyncHiddenAnnotations();
            if (pages.Length == 0) foreach (var p in Pages) p.InvalidateItems();
            else foreach (var p in pages.Distinct()) InvalidatePage(p);
            UpdateState();
            CommentsChanged?.Invoke();
        }

        /// <summary>
        /// I commenti del file che sono stati cambiati o tolti (o tutti, se sono nascosti) non li deve disegnare il
        /// PDF: li disegna l'editor come sono ora.
        /// </summary>
        private void SyncHiddenAnnotations()
        {
            if (_file == null) return;
            var current = _comments.ToDictionary(c => c.Id);
            var wanted = new Dictionary<int, HashSet<int>>();
            foreach (var o in _originalComments)
            {
                if (o.Source < 0) continue;
                bool hide = _commentsHidden || !current.TryGetValue(o.Id, out var c) || !PdfComment.SameLook(o, c);
                if (!hide) continue;
                if (!wanted.TryGetValue(o.Page, out var set)) wanted[o.Page] = set = new HashSet<int>();
                set.Add(o.Source);
            }
            foreach (var (page, source) in HiddenFieldWidgets())
            {
                if (!wanted.TryGetValue(page, out var set)) wanted[page] = set = new HashSet<int>();
                set.Add(source);
            }
            foreach (var page in wanted.Keys.Union(_hiddenAnnots.Keys).ToList())
            {
                var want = wanted.GetValueOrDefault(page) ?? new HashSet<int>();
                var have = _hiddenAnnots.GetValueOrDefault(page) ?? new HashSet<int>();
                if (want.SetEquals(have)) continue;
                var changes = want.Except(have).Select(i => (i, true)).Concat(have.Except(want).Select(i => (i, false))).ToList();
                try { _file.File.SetAnnotationsHidden(page, changes); }
                catch (Exception) { continue; }
                if (want.Count == 0) _hiddenAnnots.Remove(page);
                else _hiddenAnnots[page] = want;
                if (page < _pagesPanel.Children.Count && _pagesPanel.Children[page] is EditorPage p) p.Refresh();
            }
        }

        // ---- Strumenti dei commenti ---------------------------------------------------------------------

        internal static bool IsMarkupTool(EditTool tool) => tool is EditTool.Highlight or EditTool.Underline or EditTool.StrikeOut or EditTool.Squiggly;

        internal static CommentKind MarkupKind(EditTool tool) => tool switch
        {
            EditTool.Underline => CommentKind.Underline,
            EditTool.StrikeOut => CommentKind.StrikeOut,
            EditTool.Squiggly => CommentKind.Squiggly,
            _ => CommentKind.Highlight,
        };

        /// <summary>Segna (evidenzia, sottolinea…) il testo selezionato. False se non c'è testo selezionato.</summary>
        internal bool MarkSelection(EditTool tool)
        {
            if (Selection is not { Boxes.Count: > 0 } selection) return false;
            var quads = MergeLines(selection.Boxes);
            var color = tool == EditTool.Highlight ? Style.Highlight : Style.Color;
            var text = SelectedText();
            ClearSelection();
            AddComment(NewComment(selection.Page, MarkupKind(tool), PdfComment.Union(quads), color) with { Quads = quads, Text = "" });
            Main.SetStatus(F("comments.marked", text.Length > 40 ? text[..40] + "…" : text));
            return true;
        }

        /// <summary>I riquadri dei caratteri uniti per riga (un riquadro per riga, come fanno i lettori di PDF).</summary>
        internal static List<PageRect> MergeLines(IReadOnlyList<PageRect> boxes)
        {
            var lines = new List<PageRect>();
            foreach (var b in boxes.Where(b => b.Width > 0 && b.Height > 0).OrderBy(b => b.Y).ThenBy(b => b.X))
            {
                int i = lines.FindIndex(l => Math.Abs((l.Y + l.Height / 2) - (b.Y + b.Height / 2)) < Math.Max(l.Height, b.Height) * 0.5);
                if (i < 0) lines.Add(b);
                else lines[i] = PdfComment.Union(new[] { lines[i], b });
            }
            return lines;
        }

        /// <summary>Clic o trascinamento con uno strumento dei commenti (non i segni sul testo).</summary>
        internal void PlaceComment(int page, PagePoint a, PagePoint b, IReadOnlyList<PagePoint>? ink, EditorPage editorPage)
        {
            var box = PageRect.FromCorners(a.X, a.Y, b.X, b.Y);
            bool tiny = box.Width < 3 && box.Height < 3;
            var s = Style;
            switch (ActiveTool)
            {
                case EditTool.Note:
                {
                    var note = NewComment(page, CommentKind.Note, ClampBox(page, new PageRect(a.X - 10, a.Y - 10, 20, 20)), NoteColor);
                    AddComment(note);
                    SetTool(EditTool.Select, ask: false);
                    OpenComment(note.Id);
                    break;
                }
                case EditTool.TextBox:
                {
                    double width = tiny ? 220 : Math.Max(40, box.Width);
                    var free = NewComment(page, CommentKind.FreeText, ClampBox(page, new PageRect(a.X, a.Y, width, s.FontSize * 1.2 + 4)), s.Color);
                    AddComment(free);
                    SetTool(EditTool.Select, ask: false);
                    EditCommentText(free.Id, editorPage, isNew: true);
                    break;
                }
                case EditTool.Stamp:
                {
                    var r = tiny ? ClampBox(page, new PageRect(a.X - 90, a.Y - 25, 180, 50)) : box;
                    AddComment(NewComment(page, CommentKind.Stamp, r, _stamp.Color) with { StampName = _stamp.Name, StampLabel = _stamp.Label, Width = 2.5 });
                    SetTool(EditTool.Select, ask: false);
                    break;
                }
                case EditTool.CommentRectangle when !tiny:
                    AddComment(NewComment(page, CommentKind.Square, box, s.Color));
                    break;
                case EditTool.CommentEllipse when !tiny:
                    AddComment(NewComment(page, CommentKind.Circle, box, s.Color));
                    break;
                case EditTool.CommentLine when !tiny:
                case EditTool.CommentArrow when !tiny:
                {
                    var kind = ActiveTool == EditTool.CommentArrow ? CommentKind.Arrow : CommentKind.Line;
                    AddComment(NewComment(page, kind, PdfComment.BoundsOf(new[] { a, b }, s.StrokeWidth), s.Color) with { From = a, To = b });
                    break;
                }
                case EditTool.Pen when ink is { Count: > 0 }:
                    AddComment(NewComment(page, CommentKind.Ink, PdfComment.BoundsOf(ink, s.StrokeWidth), s.Color) with { Ink = new[] { ink } }, select: false);
                    break;
                case EditTool.Highlight when !tiny:
                    // fuori dal testo: si evidenzia il riquadro disegnato
                    AddComment(NewComment(page, CommentKind.Highlight, box, s.Highlight) with { Quads = new[] { box } }, select: false);
                    break;
            }
        }

        private PageRect ClampBox(int page, PageRect r)
        {
            var g = Pages.ElementAt(page).Geometry;
            return r with
            {
                X = Math.Clamp(r.X, 0, Math.Max(0, g.ViewWidth - r.Width)),
                Y = Math.Clamp(r.Y, 0, Math.Max(0, g.ViewHeight - r.Height)),
            };
        }

        /// <summary>Il riquadro di una casella di testo alto quanto il testo scritto.</summary>
        internal static PageRect FitFreeText(PdfComment c)
        {
            int lines = Math.Max(1, PdfComments.WrapText(c.Text, c.FontSize, c.Box.Width - 4, false).Count);
            return c.Box with { Height = lines * c.FontSize * 1.2 + 4 };
        }

        /// <summary>Il menu dei timbri; scelto uno, il clic successivo sulla pagina lo mette.</summary>
        public void ShowStampMenu(Control? anchor)
        {
            var flyout = new MenuFlyout();
            foreach (var stamp in StampChoice.All)
            {
                var item = new MenuItem { Header = new StampPreview(stamp) };
                item.Click += (_, _) => UseStamp(stamp);
                flyout.Items.Add(item);
            }
            flyout.ShowAt(anchor ?? _board);
        }

        public void UseStamp(StampChoice stamp)
        {
            _stamp = stamp;
            SetTool(EditTool.Stamp, ask: false);
        }

        // ---- Testo delle caselle sulla pagina -------------------------------------------------------------

        /// <summary>Scrive nella casella di testo direttamente sulla pagina.</summary>
        internal void EditCommentText(string id, EditorPage page, bool isNew = false)
        {
            CommitInlineEditor();
            if (_comments.FirstOrDefault(c => c.Id == id) is not { Kind: CommentKind.FreeText } c) return;
            double z = Zoom;
            var box = new TextBox
            {
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Padding = new Thickness(2 * z, 2 * z, 0, 0),
                MinHeight = 0,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(AppInfo.Accent),
                Background = new SolidColorBrush(Color.FromArgb(235, 255, 255, 255)),
                Text = c.Text,
                FontFamily = EditDrawing.Family(FontFamilyKind.Sans),
                FontSize = c.FontSize * z,
                Foreground = EditDrawing.Brush(c.Color),
                Width = Math.Max(40, c.Box.Width * z),
                Tag = isNew,
            };
            Canvas.SetLeft(box, c.Box.X * z - 1);
            Canvas.SetTop(box, c.Box.Y * z - 1);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape) { CommitCommentEditor(); e.Handled = true; }
            };
            box.LostFocus += (_, _) => CommitCommentEditor();
            _commentInline = box;
            _commentInlineId = id;
            SelectedCommentId = id;
            page.Overlay.Children.Add(box);
            page.InvalidateItems();
            // il fuoco dopo che la casella è sulla pagina (e dopo il rilascio del mouse che l'ha creata)
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (_commentInline != box) return;
                box.Focus();
                box.CaretIndex = box.Text?.Length ?? 0;
            }, Avalonia.Threading.DispatcherPriority.Background);
        }

        /// <summary>Chiude la scrittura nella casella: vuota (e appena creata) si elimina.</summary>
        private void CommitCommentEditor()
        {
            if (_commentInline == null) return;
            var box = _commentInline;
            var id = _commentInlineId!;
            bool isNew = box.Tag is true;
            _commentInline = null;
            _commentInlineId = null;
            (box.Parent as Canvas)?.Children.Remove(box);
            if (_comments.FirstOrDefault(c => c.Id == id) is not { } c) return;
            var text = (box.Text ?? "").TrimEnd();
            if (text.Length == 0 && isNew)
            {
                // la casella vuota appena creata non conta
                _comments.RemoveAll(x => x.Id == id);
                if (_undo.Count > 0) _undo.Pop();
                SelectedCommentId = null;
                CommentsUpdated(c.Page);
                CommentSelectionChanged?.Invoke();
                return;
            }
            if (text == c.Text)
            {
                InvalidatePage(c.Page);
                return;
            }
            var changed = c with { Text = text, Date = DateTime.Now };
            changed = changed with { Box = FitFreeText(changed) };
            if (isNew)
            {
                // fa parte dell'aggiunta: nessun passo di annullamento in più
                int i = _comments.FindIndex(x => x.Id == id);
                _comments[i] = changed;
                CommentsUpdated(c.Page);
            }
            else
            {
                UpdateComment(changed);
            }
        }

        private void CancelCommentEditor()
        {
            if (_commentInline == null) return;
            (_commentInline.Parent as Canvas)?.Children.Remove(_commentInline);
            _commentInline = null;
            _commentInlineId = null;
        }
    }

    /// <summary>Anteprima di un timbro nel menu.</summary>
    internal sealed class StampPreview : Control
    {
        private readonly StampChoice _stamp;

        public StampPreview(StampChoice stamp)
        {
            _stamp = stamp;
            Width = 150;
            Height = 36;
        }

        public override void Render(DrawingContext context)
        {
            var c = new PdfComment
            {
                Id = "", Kind = CommentKind.Stamp, Box = new PageRect(1, 1, Bounds.Width - 2, Bounds.Height - 2), Color = _stamp.Color,
                StampLabel = _stamp.Label, Width = 2,
            };
            CommentDrawing.Draw(context, c, 1);
        }
    }
}

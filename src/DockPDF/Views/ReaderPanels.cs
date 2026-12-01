using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DockPDF.Engine;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>Le miniature delle pagine: un clic porta alla pagina, quella in vista è evidenziata.</summary>
    public sealed class ThumbnailsPanel : DockPanel
    {
        private readonly EditorWorkspace _editor;
        private readonly StackPanel _list = new() { Spacing = 14, Margin = new Thickness(12, 8, 12, 16), HorizontalAlignment = HorizontalAlignment.Center };
        private readonly ScrollViewer _scroller = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        private readonly Slider _size = new() { Minimum = 70, Maximum = 240, Value = 130, Width = 170, VerticalAlignment = VerticalAlignment.Center };
        private int _highlighted = -1;

        public ThumbnailsPanel(EditorWorkspace editor)
        {
            _editor = editor;
            var bar = Ui.Row(8, new TextBlock { Text = T("reader.thumbSize"), Classes = { "muted" }, FontSize = 12 }, _size);
            bar.Margin = new Thickness(14, 4, 14, 6);
            DockPanel.SetDock(bar, Dock.Top);
            Children.Add(bar);
            _scroller.Content = _list;
            Children.Add(_scroller);
            _size.PropertyChanged += (_, e) =>
            {
                if (e.Property != RangeBase.ValueProperty) return;
                foreach (var t in _list.Children.OfType<Thumb>()) t.SetWidth(_size.Value);
            };
            Rebuild();
        }

        /// <summary>Ricostruisce l'elenco (documento aperto o cambiato).</summary>
        public void Rebuild()
        {
            _list.Children.Clear();
            _highlighted = -1;
            if (!_editor.HasDocument) return;
            for (int i = 0; i < _editor.PageCount; i++)
            {
                string? label = null;
                try { label = _editor.Document.PageLabel(i); } catch (Exception) { /* niente */ }
                var thumb = new Thumb(_editor, i, label ?? (i + 1).ToString(), _size.Value);
                int page = i;
                thumb.Clicked += () => _editor.GoToPage(page);
                _list.Children.Add(thumb);
            }
            Highlight();
        }

        /// <summary>Evidenzia la pagina in vista e la porta nell'elenco visibile.</summary>
        public void Highlight()
        {
            int current = _editor.CurrentPage;
            if (current == _highlighted || current >= _list.Children.Count) return;
            if (_highlighted >= 0 && _highlighted < _list.Children.Count) ((Thumb)_list.Children[_highlighted]).Selected = false;
            _highlighted = current;
            var thumb = (Thumb)_list.Children[current];
            thumb.Selected = true;
            Dispatcher.UIThread.Post(() => thumb.BringIntoView(), DispatcherPriority.Background);
        }

        private sealed class Thumb : StackPanel
        {
            private readonly EditorWorkspace _editor;
            private readonly int _index;
            private readonly Image _image = new() { Stretch = Stretch.Uniform };
            private readonly Border _frame;
            private readonly TextBlock _label;
            private CancellationTokenSource? _render;
            private int _rendered;

            public Thumb(EditorWorkspace editor, int index, string label, double width)
            {
                _editor = editor;
                _index = index;
                Spacing = 4;
                Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
                _frame = new Border { Child = _image, Background = Brushes.White, BorderThickness = new Thickness(1), Padding = new Thickness(0) };
                _frame.Bind(Border.BorderBrushProperty, _frame.GetResourceObservable("DockLine"));
                _label = new TextBlock { Text = label, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 12 };
                Children.Add(_frame);
                Children.Add(_label);
                SetWidth(width);
                PointerPressed += (_, e) =>
                {
                    if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) Clicked?.Invoke();
                };
                EffectiveViewportChanged += (_, e) =>
                {
                    if (e.EffectiveViewport.Height > 0 && e.EffectiveViewport.Bottom > -400 && e.EffectiveViewport.Top < Bounds.Height + 400) EnsureRendered();
                };
            }

            public event Action? Clicked;

            public bool Selected
            {
                set
                {
                    _frame.BorderThickness = new Thickness(value ? 3 : 1);
                    if (value) _frame.BorderBrush = Chrome.AccentBrush;
                    else _frame.Bind(Border.BorderBrushProperty, _frame.GetResourceObservable("DockLine"));
                    _label.FontWeight = value ? FontWeight.SemiBold : FontWeight.Normal;
                    _label.Foreground = value ? Chrome.AccentBrush : null;
                }
            }

            public void SetWidth(double width)
            {
                var g = _editor.Pages.ElementAtOrDefault(_index)?.Geometry;
                double ratio = g is { } geo ? geo.ViewHeight / Math.Max(1, geo.ViewWidth) : 1.414;
                _image.Width = width;
                _image.Height = width * ratio;
                if (_rendered > 0 && width > _rendered * 1.2) { _rendered = 0; EnsureRendered(); }
            }

            private void EnsureRendered()
            {
                int width = (int)Math.Round(_image.Width * 1.5);
                if (_rendered >= width || !_editor.HasDocument) return;
                _render?.Cancel();
                var cancel = _render = new CancellationTokenSource();
                _rendered = width;
                var document = _editor.Document;
                _ = Task.Run(() =>
                {
                    if (cancel.IsCancellationRequested) return null;
                    try
                    {
                        using var skia = document.Render(_index, width);
                        return Thumbs.ToAvalonia(skia);
                    }
                    catch (ObjectDisposedException) { return null; }
                }).ContinueWith(t =>
                {
                    if (t.IsCompletedSuccessfully && t.Result != null && !cancel.IsCancellationRequested)
                        Dispatcher.UIThread.Post(() => _image.Source = t.Result);
                });
            }
        }
    }

    /// <summary>I segnalibri del documento, ad albero: un clic porta alla pagina.</summary>
    public sealed class BookmarksPanel : Panel
    {
        private readonly EditorWorkspace _editor;

        public BookmarksPanel(EditorWorkspace editor)
        {
            _editor = editor;
            Rebuild();
        }

        public int Count { get; private set; }

        public void Rebuild()
        {
            Children.Clear();
            IReadOnlyList<PdfBookmark> bookmarks = Array.Empty<PdfBookmark>();
            if (_editor.HasDocument)
                try { bookmarks = _editor.Document.Bookmarks(); } catch (Exception) { /* niente */ }
            Count = bookmarks.Count;
            if (bookmarks.Count == 0)
            {
                Children.Add(Empty(T("reader.noBookmarks")));
                return;
            }
            var tree = new TreeView
            {
                ItemsSource = bookmarks,
                Margin = new Thickness(4, 0, 4, 8),
                ItemTemplate = new FuncTreeDataTemplate<PdfBookmark>(
                    (b, _) => new TextBlock { Text = b.Title.Length == 0 ? "—" : b.Title, TextWrapping = TextWrapping.Wrap, MaxWidth = 250 },
                    b => b.Children),
            };
            tree.SelectionChanged += (_, _) =>
            {
                if (tree.SelectedItem is not PdfBookmark b) return;
                if (b.Page >= 0) _editor.GoToPage(b.Page);
                else if (b.Url != null && (b.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || b.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)))
                    try { Shell.Open(b.Url); } catch (Exception) { /* niente */ }
            };
            Children.Add(tree);
        }

        internal static Control Empty(string text) => new TextBlock
        {
            Text = text,
            Classes = { "muted" },
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(16, 12),
        };
    }

    /// <summary>I file allegati al PDF: si salvano; i PDF si aprono anche in DockPDF.</summary>
    public sealed class AttachmentsPanel : StackPanel
    {
        private readonly EditorWorkspace _editor;
        private readonly MainWindow _main;

        public AttachmentsPanel(MainWindow main, EditorWorkspace editor)
        {
            _main = main;
            _editor = editor;
            Spacing = 2;
            Margin = new Thickness(6, 0, 6, 8);
            Rebuild();
        }

        public int Count { get; private set; }

        public void Rebuild()
        {
            Children.Clear();
            IReadOnlyList<PdfAttachment> list = Array.Empty<PdfAttachment>();
            if (_editor.HasDocument)
                try { list = _editor.Document.Attachments(); } catch (Exception) { /* niente */ }
            Count = list.Count;
            if (_editor.HasDocument)
            {
                var add = Ui.Button(T("attachments.add"), () => _ = _editor.AddAttachmentsAsync());
                add.Margin = new Thickness(8, 2, 8, 6);
                add.HorizontalAlignment = HorizontalAlignment.Left;
                Children.Add(add);
            }
            if (list.Count == 0)
            {
                Children.Add(BookmarksPanel.Empty(T("reader.noAttachments")));
                return;
            }
            foreach (var a in list)
            {
                var name = new TextBlock { Text = a.Name, TextTrimming = TextTrimming.CharacterEllipsis };
                var size = new TextBlock { Text = Chrome.Size(a.Size), Classes = { "muted" }, FontSize = 12 };
                var save = Chrome.IconButton(Icons.Save, T("reader.saveAttachment"), async () => await SaveAsync(a), 16, 5);
                var row = new DockPanel { Margin = new Thickness(8, 4) };
                var remove = Chrome.IconButton(Icons.Trash, T("attachments.remove"), () => _ = _editor.RemoveAttachmentAsync(a.Index), 16, 5);
                DockPanel.SetDock(remove, Dock.Right);
                row.Children.Add(remove);
                DockPanel.SetDock(save, Dock.Right);
                row.Children.Add(save);
                if (Pick.IsPdf(a.Name))
                {
                    var open = Chrome.IconButton(Icons.Open, T("reader.openAttachment"), async () => await OpenAsync(a), 16, 5);
                    DockPanel.SetDock(open, Dock.Right);
                    row.Children.Add(open);
                }
                row.Children.Add(new StackPanel { Children = { name, size }, VerticalAlignment = VerticalAlignment.Center });
                ToolTip.SetTip(row, a.Name);
                Children.Add(row);
            }
        }

        private async Task SaveAsync(PdfAttachment a)
        {
            var data = _editor.Document.AttachmentData(a.Index);
            if (data == null)
            {
                _main.ShowToast(T("reader.attachmentUnreadable"), error: true);
                return;
            }
            var type = new Avalonia.Platform.Storage.FilePickerFileType(Path.GetExtension(a.Name).TrimStart('.').ToUpperInvariant())
            {
                Patterns = new[] { "*" + Path.GetExtension(a.Name) },
            };
            var output = await Pick.SaveFile(this, T("reader.saveAttachment"), Path.GetFileName(a.Name), type,
                _editor.FilePath is { } p ? Path.GetDirectoryName(p) : null);
            if (output == null) return;
            await File.WriteAllBytesAsync(output, data);
            _main.ShowToast(F("reader.attachmentSaved", Path.GetFileName(output)), revealPath: output);
        }

        /// <summary>Un PDF allegato si apre in una nuova scheda (da una copia nella cartella temporanea).</summary>
        private async Task OpenAsync(PdfAttachment a)
        {
            var data = _editor.Document.AttachmentData(a.Index);
            if (data == null) return;
            var folder = Path.Combine(Path.GetTempPath(), "DockPDF", "Allegati", Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, Path.GetFileName(a.Name));
            await File.WriteAllBytesAsync(path, data);
            _main.OpenFiles(new[] { path });
        }
    }
}

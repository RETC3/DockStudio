using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using DockPDF.Engine;
using SkiaSharp;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>
    /// La modifica avanzata: immagini già nella pagina, link, intestazione e piè di pagina, filigrana, sfondo,
    /// ritaglio, trova e sostituisci. Quello che cambia il documento intero si applica subito a una copia di lavoro
    /// in memoria (annullabile), il resto resta una modifica fino al salvataggio.
    /// </summary>
    public sealed partial class EditorWorkspace
    {
        private IReadOnlyList<EditableLink> _originalLinks = Array.Empty<EditableLink>();
        private readonly List<EditableLink> _links = new();
        private IReadOnlyDictionary<MarkKind, string?> _marks = new Dictionary<MarkKind, string?>();
        private readonly Dictionary<(int Page, int Object), Bitmap?> _imagePreviews = new();
        private int _bakedChanges;

        /// <summary>Cambia ogni volta che si apre un documento o una sua nuova copia di lavoro.</summary>
        public int DocumentVersion { get; private set; }

        /// <summary>True se il documento è stato cambiato tutto insieme e non ancora salvato.</summary>
        public bool IsWorkingCopy => _file?.Working != null;

        public IReadOnlyList<EditableLink> EditLinks => _links;
        public string? SelectedLinkId { get; private set; }
        public EditableLink? SelectedLink => SelectedLinkId == null ? null : _links.FirstOrDefault(l => l.Id == SelectedLinkId);

        /// <summary>Le aggiunte già nel documento (intestazione, filigrana, sfondo).</summary>
        public IReadOnlyDictionary<MarkKind, string?> Marks => _marks;

        public int LinkChanges
        {
            get
            {
                var original = _originalLinks.ToDictionary(l => l.Id);
                int n = _links.Count(l => !original.TryGetValue(l.Id, out var o) || o != l);
                var ids = _links.Select(l => l.Id).ToHashSet();
                return n + _originalLinks.Count(o => !ids.Contains(o.Id));
            }
        }

        private async Task LoadLinksAsync(OpenedPdf opened)
        {
            try
            {
                _originalLinks = await Task.Run(() => opened.Working != null ? PdfLinks.Read(opened.Working, opened.File) : PdfLinks.Read(opened.Path, opened.Password, opened.File));
            }
            catch (Exception)
            {
                // il file non si legge con PDFsharp: i link si seguono lo stesso (quelli di PDFium)
                var list = new List<EditableLink>();
                for (int p = 0; p < opened.PageCount; p++)
                    try
                    {
                        list.AddRange(opened.File.Links(p).Select(l => new EditableLink(EditableLink.NewId(), p, l.Box, l.Url, l.Url == null ? l.Page : -1)));
                    }
                    catch (Exception) { /* pagina senza link leggibili */ }
                _originalLinks = list;
            }
            _links.Clear();
            _links.AddRange(_originalLinks);
            SelectedLinkId = null;
            _imagePreviews.Clear();
            // le aggiunte già presenti si cercano in sottofondo (su tutte le pagine): il documento si apre subito
            _marks = new Dictionary<MarkKind, string?>();
            _ = Task.Run(() => opened.File.Marks()).ContinueWith(t =>
            {
                if (!t.IsCompletedSuccessfully) return;
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    if (_file != opened) return;
                    _marks = t.Result;
                    UpdateState();
                });
            });
        }

        // ---- Copia di lavoro ----------------------------------------------------------------------------

        /// <summary>
        /// Applica al documento intero <paramref name="operation"/> (byte in entrata e in uscita), dopo le modifiche
        /// in sospeso: il risultato diventa la copia di lavoro. Si può annullare.
        /// </summary>
        internal async Task<bool> BakeAsync(string busy, Func<byte[], byte[]> operation)
        {
            CommitInlineEditor();
            if (_file == null) return false;
            var file = _file;
            var edits = BuildEdits();
            byte[]? result = null;
            bool ok = await RunAsync(busy, () => Task.Run(() => result = operation(PdfEditor.ApplyToBytes(file.Bytes(), edits))));
            if (!ok || result == null || _file != file) return false;
            var digital = _digital;
            PushUndo();
            PdfFile pdf;
            try { pdf = await Task.Run(() => PdfFile.Open(result, file.Name)); }
            catch (Exception ex)
            {
                _undo.Pop();
                ShowResult(F("result.failed", ex.Message), error: true);
                return false;
            }
            _bakedChanges++;
            await ShowDocumentAsync(new OpenedPdf(file.Path, file.Password, pdf) { Working = result }, _currentPage);
            _digital = digital;
            UpdateState();
            return true;
        }

        /// <summary>Annulla fino a un'altra versione del documento intero.</summary>
        private async Task RestoreDocumentAsync(Snapshot s)
        {
            if (_file == null) return;
            var file = _file;
            int page = _currentPage;
            OpenedPdf opened;
            try
            {
                opened = s.Working != null
                    ? new OpenedPdf(file.Path, file.Password, await Task.Run(() => PdfFile.Open(s.Working, file.Name))) { Working = s.Working }
                    : new OpenedPdf(file.Path, file.Password, await Task.Run(() => PdfFile.Open(file.Path, file.Password)));
            }
            catch (Exception ex)
            {
                ShowResult(F("result.failed", ex.Message), error: true);
                return;
            }
            _bakedChanges = s.Working == null ? 0 : Math.Max(0, _bakedChanges - 1);
            await ShowDocumentAsync(opened, page);
            RestoreSnapshot(s);
        }

        // ---- Intestazione, filigrana, sfondo, ritaglio ----------------------------------------------------

        /// <summary>Le impostazioni dell'aggiunta già nel documento (se fatta da DockPDF), per aggiornarla.</summary>
        public MarkSpec? MarkSettings(MarkKind kind) => _marks.TryGetValue(kind, out var json) ? PdfMarks.Deserialize(kind, json) : null;

        public async Task<bool> AddMarkAsync(MarkSpec spec)
        {
            if (spec is HeaderFooterSpec h) spec = h with { FileName = FileName ?? "", Date = DateTime.Now };
            bool ok = await BakeAsync(T("marks.applying"), bytes => PdfMarks.Add(bytes, spec));
            if (ok) Main.ShowToast(T("marks.added." + MarkKey(spec.Kind)));
            return ok;
        }

        public async Task<bool> RemoveMarkAsync(MarkKind kind)
        {
            bool ok = await BakeAsync(T("marks.applying"), bytes => PdfMarks.Remove(bytes, kind));
            if (ok) Main.ShowToast(T("marks.removed." + MarkKey(kind)));
            return ok;
        }

        internal static string MarkKey(MarkKind kind) => kind switch
        {
            MarkKind.HeaderFooter => "headerFooter",
            MarkKind.Watermark => "watermark",
            _ => "background",
        };

        /// <summary>
        /// Intestazione, filigrana o sfondo: se il documento ne ha già, un menu con Aggiungi, Aggiorna e Rimuovi;
        /// altrimenti subito la finestra per aggiungerla.
        /// </summary>
        public void ShowMarkMenu(MarkKind kind, Control? anchor)
        {
            if (_file == null) return;
            if (!_marks.ContainsKey(kind))
            {
                _ = AskMarkAsync(kind, update: false);
                return;
            }
            var flyout = new MenuFlyout();
            void Item(string key, Action action)
            {
                var item = new MenuItem { Header = T(key) };
                item.Click += (_, _) => action();
                flyout.Items.Add(item);
            }
            Item("marks.add." + MarkKey(kind), () => _ = AskMarkAsync(kind, update: false));
            Item("marks.update." + MarkKey(kind), () => _ = AskMarkAsync(kind, update: true));
            Item("marks.remove." + MarkKey(kind), () => _ = RemoveMarkAsync(kind));
            flyout.ShowAt(anchor ?? _board);
        }

        public async Task AskMarkAsync(MarkKind kind, bool update)
        {
            if (_file == null) return;
            var window = new MarkWindow(kind, update ? MarkSettings(kind) : null, _file.PageCount, _currentPage);
            var spec = await window.ShowDialog<MarkSpec?>(Main);
            if (spec != null) await AddMarkAsync(spec);
        }

        /// <summary>Ritaglio disegnato sulla pagina: si chiede a quali pagine applicarlo.</summary>
        internal async Task CropAsync(int page, PageRect box)
        {
            if (_file == null) return;
            var g = Pages.ElementAt(page).Geometry;
            var window = new CropWindow(_file.PageCount, page, box, g);
            var pages = await window.ShowDialog<IReadOnlyList<int>?>(Main);
            SetTool(EditTool.Select);
            if (pages == null || pages.Count == 0) return;
            await CropPagesAsync(pages, box.X, box.Y, g.ViewWidth - box.Right, g.ViewHeight - box.Bottom);
        }

        public async Task<bool> CropPagesAsync(IReadOnlyCollection<int> pages, double left, double top, double right, double bottom)
        {
            bool ok = await BakeAsync(T("marks.applying"), bytes => PdfMarks.Crop(bytes, pages, left, top, right, bottom));
            if (ok) Main.ShowToast(F("crop.done", pages.Count));
            return ok;
        }

        // ---- Immagini già nella pagina ------------------------------------------------------------------

        /// <summary>Si sceglie un'immagine della pagina: diventa una modifica (per ora senza cambiamenti).</summary>
        internal int PickImage(PdfPageImage image)
        {
            CommitInlineEditor();
            _items.Add(new ImageChange(image.Page, image, image.Box));
            Select(_items.Count - 1);
            return _items.Count - 1;
        }

        /// <summary>Un'aggiunta fatta durante un trascinamento: l'annullamento la toglie del tutto.</summary>
        internal int AddLive(EditItem item)
        {
            CommitInlineEditor();
            _items.Add(item);
            SelectedIndex = _items.Count - 1;
            InvalidatePage(item.Page);
            return _items.Count - 1;
        }

        /// <summary>Fine del trascinamento di una modifica nata trascinando: si annulla tutta in un passo.</summary>
        internal void CommitNewLive(int index)
        {
            var now = _items[index];
            _items.RemoveAt(index);
            PushUndo();
            _items.Insert(index, now);
            SelectedIndex = index;
            UpdateState();
        }

        /// <summary>L'immagine (anteprima) da disegnare per una modifica di immagine.</summary>
        internal Bitmap? ImagePreview(ImageChange change)
        {
            if (change.Replacement is { } data) return EditDrawing.Image(data);
            var key = (change.Image.Page, change.Image.Object);
            if (_imagePreviews.TryGetValue(key, out var bitmap)) return bitmap;
            try
            {
                using var pixels = _file?.File.ImagePixels(change.Image.Page, change.Image.Object);
                if (pixels != null)
                {
                    using var png = pixels.Encode(SKEncodedImageFormat.Png, 100);
                    bitmap = new Bitmap(new MemoryStream(png.ToArray()));
                }
            }
            catch (Exception) { bitmap = null; }
            _imagePreviews[key] = bitmap;
            return bitmap;
        }

        private ImageChange? SelectedImage => SelectedIndex is int i && i < _items.Count ? _items[i] as ImageChange : null;

        public async Task ReplaceSelectedImageAsync()
        {
            if (SelectedIndex is not int index || SelectedImage is not { } image) return;
            var files = await Pick.Files(this, T("image.replaceTitle"), false, Pick.ImageFiles);
            if (files.Count == 0) return;
            byte[] data;
            try { data = ImageBytes(files[0]); }
            catch (Exception)
            {
                Main.ShowToast(F("open.failed", Path.GetFileName(files[0])), error: true);
                return;
            }
            PushUndo();
            _items[index] = image with { Replacement = data, Deleted = false };
            InvalidatePage(image.Page);
            UpdateState();
        }

        public async Task SaveSelectedImageAsync()
        {
            if (SelectedImage is not { } image || _file == null) return;
            byte[]? png = image.Replacement;
            if (png == null)
            {
                using var pixels = _file.File.ImagePixels(image.Image.Page, image.Image.Object);
                if (pixels == null)
                {
                    Main.ShowToast(T("image.unreadable"), error: true);
                    return;
                }
                using var data = pixels.Encode(SKEncodedImageFormat.Png, 100);
                png = data.ToArray();
            }
            var name = $"{Path.GetFileNameWithoutExtension(_file.Path)}-{T("image.fileName")}-{image.Page + 1}.png";
            var output = await Pick.SaveFile(this, T("image.saveTitle"), name, Pick.PngFiles, Path.GetDirectoryName(_file.Path));
            if (output == null) return;
            await File.WriteAllBytesAsync(output, png);
            Main.ShowToast(F("image.saved", Path.GetFileName(output)), revealPath: output);
        }

        public void DeleteSelectedImage()
        {
            if (SelectedIndex is int i && SelectedImage != null) DeleteItem(i);
        }

        // ---- Link ---------------------------------------------------------------------------------------

        public void SelectLink(string? id)
        {
            if (id == SelectedLinkId) return;
            SelectedLinkId = id;
            if (id != null)
            {
                if (SelectedIndex != null) Select(null);
                if (SelectedCommentId != null) SelectComment(null);
            }
            foreach (var page in Pages) page.InvalidateItems();
            UpdateState();
        }

        public void AddLink(EditableLink link)
        {
            PushUndo();
            _links.Add(link);
            SelectLink(link.Id);
            InvalidatePage(link.Page);
            UpdateState();
        }

        public void UpdateLink(EditableLink link)
        {
            int i = _links.FindIndex(l => l.Id == link.Id);
            if (i < 0 || _links[i] == link) return;
            PushUndo();
            _links[i] = link;
            InvalidatePage(link.Page);
            UpdateState();
        }

        internal void ReplaceLinkLive(EditableLink link)
        {
            int i = _links.FindIndex(l => l.Id == link.Id);
            if (i < 0) return;
            _links[i] = link;
            InvalidatePage(link.Page);
        }

        internal void CommitLinkLive(EditableLink original)
        {
            int i = _links.FindIndex(l => l.Id == original.Id);
            if (i < 0) return;
            var now = _links[i];
            _links[i] = original;
            PushUndo();
            _links[i] = now;
            UpdateState();
        }

        public void DeleteLink(string id)
        {
            int i = _links.FindIndex(l => l.Id == id);
            if (i < 0) return;
            PushUndo();
            int page = _links[i].Page;
            _links.RemoveAt(i);
            if (SelectedLinkId == id) SelectedLinkId = null;
            InvalidatePage(page);
            UpdateState();
        }

        /// <summary>Riquadro disegnato con lo strumento Link: si chiede la destinazione.</summary>
        internal async Task NewLinkAsync(int page, PageRect box)
        {
            if (_file == null) return;
            var window = new LinkWindow(null, _file.PageCount);
            var target = await window.ShowDialog<LinkTarget?>(Main);
            if (target == null) return;
            AddLink(new EditableLink(EditableLink.NewId(), page, box, target.Url, target.Url == null ? target.Page : -1));
        }

        public async Task EditLinkAsync(string id)
        {
            if (_file == null || _links.FirstOrDefault(l => l.Id == id) is not { } link) return;
            var window = new LinkWindow(link, _file.PageCount);
            var target = await window.ShowDialog<LinkTarget?>(Main);
            if (target == null) return;
            UpdateLink(link with { Url = target.Url, TargetPage = target.Url == null ? target.Page : -1 });
        }

        /// <summary>Crea i link per gli indirizzi web scritti nel testo (dove non c'è già un link).</summary>
        public async Task<int> CreateLinksFromUrlsAsync()
        {
            if (_file == null) return 0;
            var file = _file.File;
            int count = _file.PageCount;
            var found = await Task.Run(() => Enumerable.Range(0, count).SelectMany(p => PdfLinks.FindUrls(file, p).Select(u => (Page: p, u.Url, Box: PdfLinks.Union(u.Boxes)))).ToList());
            var added = new List<EditableLink>();
            foreach (var (page, url, box) in found)
            {
                bool taken = _links.Concat(added).Any(l => l.Page == page && Overlaps(l.Box, box));
                if (!taken) added.Add(new EditableLink(EditableLink.NewId(), page, box, url, -1));
            }
            if (added.Count > 0)
            {
                PushUndo();
                _links.AddRange(added);
                foreach (var p in added.Select(l => l.Page).Distinct()) InvalidatePage(p);
                UpdateState();
            }
            Main.ShowToast(added.Count > 0 ? F("links.created", added.Count) : T("links.noneFound"));
            return added.Count;
        }

        public int RemoveAllLinks()
        {
            int n = _links.Count;
            if (n > 0)
            {
                PushUndo();
                _links.Clear();
                SelectedLinkId = null;
                foreach (var page in Pages) page.InvalidateItems();
                UpdateState();
            }
            Main.ShowToast(n > 0 ? F("links.removed", n) : T("links.none"));
            return n;
        }

        private static bool Overlaps(PageRect a, PageRect b) =>
            a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

        // ---- Trova e sostituisci ------------------------------------------------------------------------

        /// <summary>
        /// Sostituisce il testo in tutte le pagine (riga per riga: una frase che va a capo non si trova).
        /// Restituisce quante volte lo ha sostituito.
        /// </summary>
        public async Task<int> ReplaceAllAsync(string find, string replacement, bool matchCase, bool wholeWords)
        {
            CommitInlineEditor();
            if (_file == null || string.IsNullOrEmpty(find)) return 0;
            var file = _file.File;
            int count = _file.PageCount;
            // i blocchi di testo delle pagine non ancora lette, in sottofondo
            var missing = Enumerable.Range(0, count).Where(p => !_blocks.ContainsKey(p)).ToList();
            var read = await Task.Run(() => missing.ToDictionary(p => p, p =>
            {
                try { return file.TextBlocks(p); }
                catch (Exception) { return (IReadOnlyList<PdfTextBlock>)Array.Empty<PdfTextBlock>(); }
            }));
            if (_file?.File != file) return 0;
            foreach (var (p, blocks) in read) _blocks[p] = blocks;

            string pattern = Regex.Escape(find);
            if (wholeWords) pattern = @"(?<!\w)" + pattern + @"(?!\w)";
            var regex = new Regex(pattern, matchCase ? RegexOptions.None : RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            int replaced = 0;
            var changes = new List<(int Index, EditItem Item)>();
            for (int i = 0; i < _items.Count; i++)
                if (_items[i] is TextReplacement r && regex.IsMatch(r.NewText))
                {
                    replaced += regex.Matches(r.NewText).Count;
                    changes.Add((i, r with { NewText = regex.Replace(r.NewText, replacement.Replace("$", "$$")) }));
                }
            var added = new List<EditItem>();
            for (int p = 0; p < count; p++)
                foreach (var block in BlocksOf(p))
                {
                    int n = regex.Matches(block.Text).Count;
                    if (n == 0) continue;
                    replaced += n;
                    added.Add(new TextReplacement(p, block, regex.Replace(block.Text, replacement.Replace("$", "$$"))));
                }
            if (replaced == 0) return 0;
            PushUndo();
            foreach (var (index, item) in changes) _items[index] = item;
            _items.AddRange(added);
            SelectedIndex = null;
            foreach (var page in Pages) page.InvalidateItems();
            UpdateState();
            return replaced;
        }

        public async Task AskReplaceAsync()
        {
            if (_file == null) return;
            var window = new ReplaceWindow(this);
            await window.ShowDialog(Main);
        }
    }
}

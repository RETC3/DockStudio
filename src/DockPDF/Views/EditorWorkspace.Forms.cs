using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using DockPDF.Engine;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>
    /// Moduli e firma: preparare il modulo (campi nuovi, spostati, cambiati, tolti, trovati da soli), appiattirlo,
    /// esportare e importare i dati, e i segni di Compila e firma (spunta, croce, punto, linea, data, sigla).
    /// </summary>
    public sealed partial class EditorWorkspace
    {
        private IReadOnlyList<DesignField> _originalDesign = Array.Empty<DesignField>();
        private readonly List<DesignField> _design = new();
        private string? _lastRadioGroup;

        public IReadOnlyList<DesignField> DesignFields => _design;
        public string? SelectedFieldId { get; private set; }
        public DesignField? SelectedField => SelectedFieldId == null ? null : _design.FirstOrDefault(f => f.Id == SelectedFieldId);

        /// <summary>True se il documento ha campi del modulo (anche nuovi, non ancora salvati).</summary>
        public bool HasDesignFields => _design.Count > 0;

        public int DesignChanges
        {
            get
            {
                var original = _originalDesign.ToDictionary(f => f.Id);
                int n = _design.Count(f => !original.TryGetValue(f.Id, out var o) || o != f);
                var ids = _design.Select(f => f.Id).ToHashSet();
                return n + _originalDesign.Count(o => !ids.Contains(o.Id));
            }
        }

        /// <summary>True per i campi nuovi o cambiati e non ancora salvati.</summary>
        internal bool IsFieldChanged(DesignField field) => _originalDesign.FirstOrDefault(o => o.Id == field.Id) is not { } o || o != field;

        internal static bool IsFieldTool(EditTool tool) => tool is >= EditTool.FieldText and <= EditTool.FieldSignature;

        internal static bool IsFormTool(EditTool tool) => tool == EditTool.FormSelect || IsFieldTool(tool);

        internal static DesignFieldKind FieldKind(EditTool tool) => tool switch
        {
            EditTool.FieldDate => DesignFieldKind.Date,
            EditTool.FieldCheck => DesignFieldKind.CheckBox,
            EditTool.FieldRadio => DesignFieldKind.Radio,
            EditTool.FieldCombo => DesignFieldKind.ComboBox,
            EditTool.FieldList => DesignFieldKind.ListBox,
            EditTool.FieldButton => DesignFieldKind.Button,
            EditTool.FieldSignature => DesignFieldKind.Signature,
            _ => DesignFieldKind.Text,
        };

        private async Task LoadDesignAsync(OpenedPdf opened)
        {
            try
            {
                _originalDesign = await Task.Run(() => opened.Working != null ? PdfFormDesign.Read(opened.Working, opened.File) : PdfFormDesign.Read(opened.Path, opened.Password, opened.File));
            }
            catch (Exception)
            {
                _originalDesign = Array.Empty<DesignField>();
            }
            _design.Clear();
            _design.AddRange(_originalDesign);
            SelectedFieldId = null;
            _lastRadioGroup = null;
        }

        /// <summary>I campi del file cambiati o tolti: non li deve disegnare il PDF (li mostra l'editor come sono ora).</summary>
        private IEnumerable<(int Page, int Source)> HiddenFieldWidgets()
        {
            var current = _design.ToDictionary(f => f.Id);
            foreach (var o in _originalDesign)
                if (o.Source >= 0 && (!current.TryGetValue(o.Id, out var c) || c != o))
                    yield return (o.Page, o.Source);
        }

        /// <summary>I riquadri dei campi da compilare che non sono stati cambiati nella preparazione del modulo.</summary>
        private bool IsWidgetUnchanged(int page, PageRect box)
        {
            var current = _design.ToDictionary(f => f.Id);
            foreach (var o in _originalDesign)
                if (o.Page == page && Math.Abs(o.Box.X - box.X) < 0.5 && Math.Abs(o.Box.Y - box.Y) < 0.5 && Math.Abs(o.Box.Width - box.Width) < 0.5)
                    return current.TryGetValue(o.Id, out var c) && c == o;
            return true;
        }

        /// <summary>I campi firma vuoti della pagina (si può firmare digitalmente lì dentro).</summary>
        public IReadOnlyList<DesignField> EmptySignatureFields(int page)
        {
            var current = _design.ToDictionary(f => f.Id);
            return _originalDesign.Where(o => o.Page == page && o.Kind == DesignFieldKind.Signature && !o.Signed
                                               && current.TryGetValue(o.Id, out var c) && c == o).ToList();
        }

        // ---- Campi: scelta, aggiunta, modifica ----------------------------------------------------------

        public void SelectField(string? id)
        {
            if (id == SelectedFieldId) return;
            SelectedFieldId = id;
            if (id != null)
            {
                if (SelectedIndex != null) Select(null);
                if (SelectedCommentId != null) SelectComment(null);
                if (SelectedLinkId != null) SelectLink(null);
                if (SelectedField is { Kind: DesignFieldKind.Radio } radio) _lastRadioGroup = radio.Name;
            }
            foreach (var page in Pages) page.InvalidateItems();
            SyncStyleBar();
            UpdateState();
        }

        private void FieldsChanged(params int[] pages)
        {
            SyncHiddenAnnotations();
            if (pages.Length == 0) foreach (var p in Pages) p.InvalidateItems();
            else foreach (var p in pages.Distinct()) InvalidatePage(p);
            SyncStyleBar();
            UpdateState();
        }

        /// <summary>Prefisso dei nomi automatici dei campi nuovi (Testo1, Casella1...).</summary>
        private static string Prefix(DesignFieldKind kind) => T("field.prefix." + FieldWindow.KindKey(kind));

        /// <summary>Un campo nuovo del tipo indicato: nel riquadro disegnato, oppure di grandezza normale dove si è cliccato.</summary>
        internal DesignField AddField(DesignFieldKind kind, int page, PageRect? drawn, PagePoint at)
        {
            var (w, h) = kind switch
            {
                DesignFieldKind.CheckBox or DesignFieldKind.Radio => (14.0, 14.0),
                DesignFieldKind.Date => (110.0, 20.0),
                DesignFieldKind.ListBox => (150.0, 60.0),
                DesignFieldKind.Button => (90.0, 22.0),
                DesignFieldKind.Signature => (180.0, 50.0),
                _ => (160.0, 20.0),
            };
            var box = drawn is { Width: >= 6, Height: >= 6 } d ? d : Centered(at, w, h, page);
            var names = _design.Select(f => f.Name).ToList();
            string name;
            var props = new FieldProps();
            if (kind == DesignFieldKind.Radio)
            {
                // un pulsante d'opzione si aggiunge al gruppo dell'ultimo scelto, se c'è
                string? group = _lastRadioGroup != null && _design.Any(f => f.Kind == DesignFieldKind.Radio && f.Name == _lastRadioGroup) ? _lastRadioGroup : null;
                name = group ?? PdfFormDesign.FreeName(T("field.prefix.group"), names);
                var exports = _design.Where(f => f.Kind == DesignFieldKind.Radio && f.Name == name).Select(f => f.Props.Export).ToList();
                props = props with { Export = PdfFormDesign.FreeName(T("field.prefix.choice"), exports) };
                _lastRadioGroup = name;
            }
            else
            {
                name = PdfFormDesign.FreeName(Prefix(kind), names);
                props = kind switch
                {
                    DesignFieldKind.ComboBox or DesignFieldKind.ListBox => props with { Options = new[] { T("field.option") + " 1", T("field.option") + " 2", T("field.option") + " 3" } },
                    DesignFieldKind.Button => props with { Caption = T("field.buttonCaption"), Border = Argb.FromRgb(0x6B, 0x72, 0x80) },
                    _ => props,
                };
            }
            var field = new DesignField(DesignField.NewId(), name, kind, page, box, props);
            PushUndo();
            _design.Add(field);
            SelectedFieldId = null;
            SelectField(field.Id);
            FieldsChanged(page);
            return field;
        }

        public void UpdateField(DesignField field)
        {
            int i = _design.FindIndex(f => f.Id == field.Id);
            if (i < 0 || _design[i] == field) return;
            PushUndo();
            string oldName = _design[i].Name;
            _design[i] = field;
            // il nome di un gruppo di pulsanti d'opzione vale per tutto il gruppo
            if (field.Kind == DesignFieldKind.Radio && field.Name != oldName)
                for (int k = 0; k < _design.Count; k++)
                    if (k != i && _design[k].Kind == DesignFieldKind.Radio && _design[k].Name == oldName)
                        _design[k] = _design[k] with { Name = field.Name };
            if (field.Kind == DesignFieldKind.Radio) _lastRadioGroup = field.Name;
            FieldsChanged();
        }

        internal void ReplaceFieldLive(DesignField field)
        {
            int i = _design.FindIndex(f => f.Id == field.Id);
            if (i < 0) return;
            int before = _design[i].Page;
            _design[i] = field;
            InvalidatePage(before);
            InvalidatePage(field.Page);
        }

        internal void CommitFieldLive(DesignField original)
        {
            int i = _design.FindIndex(f => f.Id == original.Id);
            if (i < 0) return;
            var now = _design[i];
            _design[i] = original;
            PushUndo();
            _design[i] = now;
            FieldsChanged(now.Page);
        }

        public void DeleteField(string id)
        {
            int i = _design.FindIndex(f => f.Id == id);
            if (i < 0 || _design[i].Signed) return;
            PushUndo();
            int page = _design[i].Page;
            _design.RemoveAt(i);
            if (SelectedFieldId == id) SelectedFieldId = null;
            FieldsChanged(page);
        }

        /// <summary>Toglie tutti i campi del modulo (non quelli già firmati).</summary>
        public int RemoveAllFields()
        {
            int n = _design.Count(f => !f.Signed);
            if (n > 0)
            {
                PushUndo();
                _design.RemoveAll(f => !f.Signed);
                SelectedFieldId = null;
                FieldsChanged();
            }
            Main.ShowToast(n > 0 ? F("form.removedAll", n) : T("form.noFields"));
            return n;
        }

        /// <summary>La finestra delle proprietà del campo.</summary>
        public async Task EditFieldAsync(string id)
        {
            if (_design.FirstOrDefault(f => f.Id == id) is not { } field) return;
            var others = _design.Where(f => f.Id != id && !(f.Kind == DesignFieldKind.Radio && f.Name == field.Name)).Select(f => f.Name).ToHashSet();
            var window = new FieldWindow(field, others);
            var changed = await window.ShowDialog<DesignField?>(Main);
            if (changed != null) UpdateField(changed);
        }

        public Task EditSelectedFieldAsync() => SelectedFieldId is { } id ? EditFieldAsync(id) : Task.CompletedTask;

        /// <summary>
        /// Trova da sé i campi del modulo stampato (righe di trattini bassi o di puntini, quadratini) e li aggiunge,
        /// con il nome preso dall'etichetta. Restituisce quanti ne ha aggiunti.
        /// </summary>
        public async Task<int> DetectFieldsAsync()
        {
            CommitInlineEditor();
            if (_file == null) return 0;
            var file = _file.File;
            int count = _file.PageCount;
            var found = await Task.Run(() => Enumerable.Range(0, count).SelectMany(p =>
            {
                try { return PdfFormData.Detect(file, p).Select(f => (Page: p, f.Kind, f.Box, f.Label)); }
                catch (Exception) { return Enumerable.Empty<(int, DesignFieldKind, PageRect, string)>(); }
            }).ToList());
            if (_file?.File != file) return 0;
            var added = new List<DesignField>();
            var names = _design.Select(f => f.Name).ToList();
            foreach (var (page, kind, box, label) in found)
            {
                if (_design.Concat(added).Any(f => f.Page == page && Overlaps(f.Box, box))) continue;
                string baseName = string.Concat(label.Where(ch => char.IsLetterOrDigit(ch) || ch is ' ' or '_' or '-')).Trim();
                if (baseName.Length == 0) baseName = Prefix(kind);
                string name = names.Contains(baseName) || baseName == Prefix(kind) ? PdfFormDesign.FreeName(baseName, names) : baseName;
                names.Add(name);
                added.Add(new DesignField(DesignField.NewId(), name, kind, page, box, new FieldProps { Tooltip = label }));
            }
            if (added.Count > 0)
            {
                PushUndo();
                _design.AddRange(added);
                FieldsChanged();
            }
            Main.ShowToast(added.Count > 0 ? F("form.detected", added.Count) : T("form.noneDetected"));
            return added.Count;
        }

        // ---- Appiattire, dati, reimposta -----------------------------------------------------------------

        /// <summary>Chiede cosa appiattire e lo fa sulla copia di lavoro (si può annullare fino al salvataggio).</summary>
        public async Task AskFlattenAsync()
        {
            if (_file == null) return;
            var choice = await new FlattenWindow(_design.Count > 0 || _fields.Count > 0, _comments.Count > 0).ShowDialog<(bool Fields, bool Comments)?>(Main);
            if (choice is { } c) await FlattenAsync(c.Fields, c.Comments);
        }

        public async Task<bool> FlattenAsync(bool fields, bool comments)
        {
            if (!fields && !comments) return false;
            // i valori compilati entrano nella copia di lavoro prima di appiattire (BakeAsync applica le modifiche)
            bool ok = await BakeAsync(T("flatten.applying"), bytes => PdfFormData.Flatten(bytes, fields, comments));
            if (ok) Main.ShowToast(T("flatten.done"));
            return ok;
        }

        /// <summary>I valori dei campi come sono ora, nel formato dei dati dei moduli (caselle: stato oppure Off).</summary>
        internal List<(string Name, string Value)> CurrentFormData() => _fields.Select(f =>
        {
            string value = _fieldValues.TryGetValue(f.Name, out var v) ? v : f.Value;
            return (f.Name, PdfFormData.ExportValue(f with { Value = value }));
        }).ToList();

        public async Task<string?> ExportDataAsync(string? output = null)
        {
            if (_file == null) return null;
            if (_fields.Count == 0) { Main.ShowToast(T("form.noData"), error: true); return null; }
            output ??= await Pick.SaveFile(this, T("form.exportTitle"), Path.GetFileNameWithoutExtension(_file.Path) + ".xfdf", Pick.XfdfFiles, Path.GetDirectoryName(_file.Path));
            if (output == null) return null;
            var data = CurrentFormData();
            string name = Path.GetFileName(_file.Path);
            await Task.Run(() => PdfFormData.ExportXfdf(output, name, data));
            Main.ShowToast(F("form.exported", Path.GetFileName(output)), revealPath: output);
            return output;
        }

        /// <summary>Compila il modulo con i valori di un file di dati (XFDF o FDF). Restituisce quanti campi ha compilato.</summary>
        public async Task<int> ImportDataAsync(string? path = null)
        {
            if (_file == null) return 0;
            if (path == null)
            {
                var files = await Pick.Files(this, T("form.importTitle"), false, Pick.FormDataFiles);
                if (files.Count == 0) return 0;
                path = files[0];
            }
            IReadOnlyDictionary<string, string> data;
            try { data = await Task.Run(() => PdfFormData.ReadData(path)); }
            catch (Exception ex)
            {
                Main.ShowToast(F("result.failed", ex.Message), error: true);
                return 0;
            }
            var changes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var field in _fields)
            {
                if (!data.TryGetValue(field.Name, out var value)) continue;
                changes[field.Name] = field.Kind switch
                {
                    FormFieldKind.CheckBox => value.Length > 0 && value != "Off" ? "true" : "false",
                    FormFieldKind.Radio => value.Length > 0 ? value : "Off",
                    _ => value,
                };
            }
            if (changes.Count > 0)
            {
                PushUndo();
                foreach (var (k, v) in changes) _fieldValues[k] = v;
                foreach (var p in Pages) LayoutFields(p, p.FieldsCanvas);
                UpdateState();
            }
            Main.ShowToast(changes.Count > 0 ? F("form.imported", changes.Count) : T("form.nothingImported"), error: changes.Count == 0);
            return changes.Count;
        }

        /// <summary>Raccoglie in un CSV i dati di più moduli compilati (PDF, XFDF, FDF).</summary>
        public async Task MergeDataAsync()
        {
            var files = await Pick.Files(this, T("form.mergeTitle"), true, Pick.FilledForms);
            if (files.Count == 0) return;
            string? folder = Path.GetDirectoryName(files[0]);
            var output = await Pick.SaveFile(this, T("form.mergeSaveTitle"), T("form.mergeFileName") + ".csv", Pick.CsvFiles, folder);
            if (output == null) return;
            int rows = 0;
            bool ok = await RunAsync(T("form.merging"), () => Task.Run(() => rows = PdfFormData.MergeCsv(files, output)));
            if (ok) Main.ShowToast(F("form.merged", rows, Path.GetFileName(output)), revealPath: output);
        }

        // ---- Compila e firma ----------------------------------------------------------------------------

        /// <summary>Clic con uno strumento di Compila e firma: spunta, croce, punto, linea o la data di oggi.</summary>
        internal void PlaceMark(int page, PagePoint at, EditorPage editorPage)
        {
            var style = Style;
            switch (ActiveTool)
            {
                case EditTool.Date:
                {
                    string date = DateTime.Now.ToString("d", CultureInfo.CurrentCulture);
                    double w = EditDrawing.Text(date, style.Family, style.FontSize, style.Color, style.Bold, style.Italic, 1, null).Width + 4;
                    var box = new PageRect(at.X, at.Y - style.FontSize * 0.6, w, style.FontSize * 1.2);
                    Add(new TextItem(page, box, date, style.Family, style.FontSize, style.Color, style.Bold, style.Italic));
                    break;
                }
                case EditTool.LineMark:
                    Add(new SymbolItem(page, Centered(at, 60, 4, page), SymbolKind.Line, style.Color));
                    break;
                default:
                {
                    var kind = ActiveTool switch { EditTool.Cross => SymbolKind.Cross, EditTool.Dot => SymbolKind.Dot, _ => SymbolKind.Check };
                    double s = Math.Clamp(style.FontSize * 1.1, 8, 40);
                    Add(new SymbolItem(page, Centered(at, s, s, page), kind, style.Color));
                    break;
                }
            }
        }
    }
}

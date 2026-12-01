using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using DockPDF.Engine;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>Le schede in alto: cosa mostra il pannello degli strumenti a sinistra.</summary>
    public enum ToolMode
    {
        AllTools,
        Edit,
        Convert,
        Sign,

        /// <summary>Commenti: si apre da "Aggiungi commenti" (non ha una scheda in alto).</summary>
        Comment,

        /// <summary>Preparare un modulo: si apre da Firma elettronica o da Tutti gli strumenti.</summary>
        Form,
    }

    /// <summary>
    /// Il pannello a sinistra: tutti gli strumenti, oppure quelli per modificare, convertire o firmare il documento
    /// della scheda attiva.
    /// </summary>
    public sealed class ToolsPanel : Border
    {
        private readonly MainWindow _main;
        private readonly TextBlock _title = new() { Classes = { "heading" }, FontSize = 16, VerticalAlignment = VerticalAlignment.Center };
        private readonly StackPanel _content = new() { Spacing = 1, Margin = new Thickness(8, 0, 8, 16) };

        public ToolsPanel(MainWindow main)
        {
            _main = main;
            Width = 262;
            BorderThickness = new Thickness(0, 0, 1, 0);
            Chrome.Surface(this);
            var close = Chrome.IconButton(Icons.Close, T("tools.close"), () => _main.ToggleToolsPanel(), 14, 6);
            var header = new DockPanel { Margin = new Thickness(18, 12, 10, 6) };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            header.Children.Add(_title);
            DockPanel.SetDock(header, Dock.Top);
            var rule = Chrome.Rule();
            rule.Margin = new Thickness(14, 2, 14, 4);
            DockPanel.SetDock(rule, Dock.Top);
            Child = new DockPanel
            {
                Children =
                {
                    header,
                    rule,
                    new ScrollViewer { Content = _content, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
                },
            };
        }

        /// <summary>Colore del simbolo di ogni strumento negli elenchi.</summary>
        public static IBrush Color(PdfTool tool) => new SolidColorBrush(tool switch
        {
            PdfTool.Edit => Avalonia.Media.Color.FromRgb(0xD6, 0x33, 0x84),
            PdfTool.Sign => Avalonia.Media.Color.FromRgb(0x7E, 0x57, 0xC2),
            PdfTool.Comment => Avalonia.Media.Color.FromRgb(0xF0, 0x8C, 0x00),
            PdfTool.Organize or PdfTool.Ocr => Avalonia.Media.Color.FromRgb(0x2E, 0x9E, 0x5B),
            PdfTool.Merge or PdfTool.Split or PdfTool.PdfToImages => Avalonia.Media.Color.FromRgb(0x2F, 0x6F, 0xE0),
            PdfTool.Protect or PdfTool.Unlock => Avalonia.Media.Color.FromRgb(0x1E, 0x88, 0xC8),
            _ => Avalonia.Media.Color.FromRgb(0xE0, 0x41, 0x3A),
        });

        /// <summary>Ricostruisce il contenuto per la modalità e la scheda attiva.</summary>
        public void Rebuild(ToolMode mode, DocumentTab? doc)
        {
            _content.Children.Clear();
            var editor = doc?.Editor;
            bool loaded = editor?.HasDocument == true;
            switch (mode)
            {
                case ToolMode.AllTools:
                    _title.Text = T("mode.allTools");
                    foreach (var tool in new[] { PdfTool.PdfToImages, PdfTool.Sign, PdfTool.Edit, PdfTool.ImagesToPdf, PdfTool.Merge, PdfTool.Organize, PdfTool.Comment, PdfTool.Split, PdfTool.Ocr, PdfTool.Protect, PdfTool.Unlock, PdfTool.Compress })
                    {
                        Add(ToolButton(tool));
                        if (tool == PdfTool.Sign)
                            Add(Chrome.ListButton(Icons.Form, T("form.prepare"), _main.OpenFormMode, Color(PdfTool.Sign), T("form.prepareTip")));
                    }
                    break;

                case ToolMode.Form:
                    _title.Text = T("mode.formTitle");
                    if (!loaded)
                    {
                        AddOpenHint(T("tools.openToForm"));
                        break;
                    }
                    Add(Chrome.Section(T("tools.addFields")));
                    AddEditTool(editor!, EditTool.FieldText, Icons.FieldText, "editor.tool.fieldText");
                    AddEditTool(editor!, EditTool.FieldDate, Icons.Calendar, "editor.tool.fieldDate");
                    AddEditTool(editor!, EditTool.FieldCheck, Icons.CheckBox, "editor.tool.fieldCheck");
                    AddEditTool(editor!, EditTool.FieldRadio, Icons.Radio, "editor.tool.fieldRadio");
                    AddEditTool(editor!, EditTool.FieldCombo, Icons.Dropdown, "editor.tool.fieldCombo");
                    AddEditTool(editor!, EditTool.FieldList, Icons.ListBox, "editor.tool.fieldList");
                    AddEditTool(editor!, EditTool.FieldButton, Icons.Button, "editor.tool.fieldButton");
                    AddEditTool(editor!, EditTool.FieldSignature, Icons.Signature, "editor.tool.fieldSignature");
                    Add(Chrome.Section(T("tools.formFields")));
                    AddEditTool(editor!, EditTool.FormSelect, Icons.Cursor, "editor.tool.formSelect");
                    Add(Chrome.ListButton(Icons.Wand, T("form.detect"), () => _ = editor!.DetectFieldsAsync(), null, T("form.detectTip")));
                    if (editor!.SelectedField != null)
                        Add(Chrome.ListButton(Icons.Properties, T("field.properties") + "…", () => _ = editor.EditSelectedFieldAsync()));
                    if (editor.HasDesignFields)
                        Add(Chrome.ListButton(Icons.Eraser, T("form.removeAll"), () => editor.RemoveAllFields(), null, T("form.removeAllTip")));
                    Add(Chrome.Section(T("tools.formData")));
                    Add(Chrome.ListButton(Icons.Export, T("form.export"), () => _ = editor.ExportDataAsync(), null, T("form.exportTip")));
                    Add(Chrome.ListButton(Icons.Import, T("form.import"), () => _ = editor.ImportDataAsync(), null, T("form.importTip")));
                    Add(Chrome.ListButton(Icons.Table, T("form.merge"), () => _ = editor.MergeDataAsync(), null, T("form.mergeTip")));
                    if (editor.HasForm) Add(Chrome.ListButton(Icons.Undo, T("cmd.clearForm"), editor.ClearForm, null, T("form.resetTip")));
                    Add(Chrome.Section(T("tools.more")));
                    Add(Chrome.ListButton(Icons.Flatten, T("flatten.tool"), () => _ = editor.AskFlattenAsync(), null, T("flatten.tip")));
                    Add(Chrome.ListButton(Icons.Signature, T("form.backToSign"), () => _main.SetMode(ToolMode.Sign)));
                    if (editor.CanUndo) Add(Chrome.ListButton(Icons.Undo, T("editor.undo") + "  (Ctrl+Z)", editor.Undo));
                    break;

                case ToolMode.Edit:
                    _title.Text = T("mode.editTitle");
                    if (!loaded)
                    {
                        AddOpenHint(T("tools.openToEdit"));
                        break;
                    }
                    Add(Chrome.Section(T("tools.addContent")));
                    AddEditTool(editor!, EditTool.EditText, Icons.EditText, "editor.tool.editText");
                    AddEditTool(editor!, EditTool.Text, Icons.TextT, "editor.tool.text");
                    AddEditTool(editor!, EditTool.Image, Icons.Image, "editor.tool.image");
                    AddEditTool(editor!, EditTool.Highlight, Icons.Highlighter, "editor.tool.highlight");
                    AddEditTool(editor!, EditTool.Whiteout, Icons.Whiteout, "editor.tool.whiteout");
                    Add(Chrome.ListButton(Icons.Replace, T("replace.title") + "…", () => _ = editor!.AskReplaceAsync(), null, T("replace.tip")));
                    Add(Chrome.Section(T("tools.links")));
                    AddEditTool(editor!, EditTool.Link, Icons.Link, "editor.tool.link");
                    Add(Chrome.ListButton(Icons.LinkWeb, T("links.fromUrls"), () => _ = editor!.CreateLinksFromUrlsAsync(), null, T("links.fromUrlsTip")));
                    Add(Chrome.ListButton(Icons.Unlink, T("links.removeAll"), () => editor!.RemoveAllLinks(), null, T("links.removeAllTip")));
                    Add(Chrome.Section(T("tools.pageDesign")));
                    AddMark(editor!, MarkKind.HeaderFooter, Icons.HeaderFooter);
                    AddMark(editor!, MarkKind.Watermark, Icons.Watermark);
                    AddMark(editor!, MarkKind.Background, Icons.Background);
                    AddEditTool(editor!, EditTool.Crop, Icons.Crop, "editor.tool.crop");
                    Add(Chrome.Section(T("tools.draw")));
                    AddEditTool(editor!, EditTool.Rectangle, Icons.Rectangle, "editor.tool.rectangle");
                    AddEditTool(editor!, EditTool.Ellipse, Icons.Ellipse, "editor.tool.ellipse");
                    AddEditTool(editor!, EditTool.Line, Icons.Line, "editor.tool.line");
                    AddEditTool(editor!, EditTool.Arrow, Icons.Arrow, "editor.tool.arrow");
                    AddEditTool(editor!, EditTool.Pen, Icons.Pen, "editor.tool.pen");
                    Add(Chrome.Section(T("tools.pages")));
                    Add(ToolButton(PdfTool.Organize));
                    Add(ToolButton(PdfTool.Split));
                    Add(ToolButton(PdfTool.Merge));
                    if (editor!.CanUndo)
                    {
                        Add(Chrome.Section(T("tools.more")));
                        Add(Chrome.ListButton(Icons.Undo, T("editor.undo") + "  (Ctrl+Z)", editor.Undo));
                    }
                    break;

                case ToolMode.Comment:
                {
                    _title.Text = T("mode.commentTitle");
                    if (!loaded)
                    {
                        AddOpenHint(T("tools.openToComment"));
                        break;
                    }
                    Add(Chrome.Section(T("tools.commentText")));
                    AddEditTool(editor!, EditTool.Note, Icons.Comment, "editor.tool.note");
                    AddEditTool(editor!, EditTool.Highlight, Icons.Highlighter, "editor.tool.highlight");
                    AddEditTool(editor!, EditTool.Underline, Icons.Underline, "editor.tool.underline");
                    AddEditTool(editor!, EditTool.StrikeOut, Icons.StrikeOut, "editor.tool.strikeOut");
                    AddEditTool(editor!, EditTool.Squiggly, Icons.Squiggly, "editor.tool.squiggly");
                    AddEditTool(editor!, EditTool.TextBox, Icons.TextT, "editor.tool.textBox");
                    Button? stamp = null;
                    stamp = Chrome.ListButton(Icons.Stamp, T("editor.tool.stamp") + " ▾", () => editor!.ShowStampMenu(stamp), null, T("editor.tool.stampTip"));
                    if (editor!.ActiveTool == EditTool.Stamp)
                    {
                        stamp.Background = Chrome.AccentTint(36);
                        stamp.FontWeight = FontWeight.SemiBold;
                    }
                    Add(stamp);
                    Add(Chrome.Section(T("tools.commentDraw")));
                    AddEditTool(editor!, EditTool.Pen, Icons.Pen, "editor.tool.pen");
                    AddEditTool(editor!, EditTool.CommentRectangle, Icons.Rectangle, "editor.tool.rectangle");
                    AddEditTool(editor!, EditTool.CommentEllipse, Icons.Ellipse, "editor.tool.ellipse");
                    AddEditTool(editor!, EditTool.CommentLine, Icons.Line, "editor.tool.line");
                    AddEditTool(editor!, EditTool.CommentArrow, Icons.Arrow, "editor.tool.arrow");
                    Add(Chrome.Section(T("tools.more")));
                    Add(Chrome.ListButton(Icons.Comment, T("comments.panel"), () => doc!.ShowPanel(SidePanel.Comments, toggle: false)));
                    Add(Chrome.ListButton(Icons.Eye, T(editor.CommentsHidden ? "comments.show" : "comments.hide"), () => { editor.SetCommentsHidden(!editor.CommentsHidden); _main.ToolsPanelChanged(doc!); }));
                    if (editor.CanUndo) Add(Chrome.ListButton(Icons.Undo, T("editor.undo") + "  (Ctrl+Z)", editor.Undo));
                    break;
                }

                case ToolMode.Convert:
                    _title.Text = T("mode.convertTitle");
                    Add(Chrome.Section(T("tools.export")));
                    Add(ToolButton(PdfTool.PdfToImages));
                    Add(Chrome.Section(T("tools.create")));
                    Add(ToolButton(PdfTool.ImagesToPdf));
                    Add(ToolButton(PdfTool.Merge));
                    Add(Chrome.Section(T("tools.optimize")));
                    Add(ToolButton(PdfTool.Ocr));
                    Add(ToolButton(PdfTool.Compress));
                    break;

                case ToolMode.Sign:
                    _title.Text = T("mode.signTitle");
                    if (!loaded)
                    {
                        AddOpenHint(T("tools.openToSign"));
                        break;
                    }
                    Add(Chrome.Section(T("tools.fillSign")));
                    Button? hand = null;
                    hand = Chrome.ListButton(Icons.Signature, T("editor.tool.signature") + " ▾", () => editor!.ShowSignatureMenu(hand), ToolsPanel.Color(PdfTool.Sign), T("editor.tool.signatureTip"));
                    Add(hand);
                    Button? initials = null;
                    initials = Chrome.ListButton(Icons.Initials, T("editor.tool.initials") + " ▾", () => editor!.ShowInitialsMenu(initials), ToolsPanel.Color(PdfTool.Sign), T("editor.tool.initialsTip"));
                    Add(initials);
                    AddEditTool(editor!, EditTool.Text, Icons.TextT, "editor.tool.text");
                    AddEditTool(editor!, EditTool.Date, Icons.Calendar, "editor.tool.date");
                    AddEditTool(editor!, EditTool.Check, Icons.CheckMark, "editor.tool.check");
                    AddEditTool(editor!, EditTool.Cross, Icons.CrossMark, "editor.tool.cross");
                    AddEditTool(editor!, EditTool.Dot, Icons.DotMark, "editor.tool.dot");
                    AddEditTool(editor!, EditTool.LineMark, Icons.Line, "editor.tool.lineMark");
                    if (editor!.HasForm)
                    {
                        var clear = Chrome.ListButton(Icons.Eraser, T("cmd.clearForm"), editor.ClearForm, null, T("form.resetTip"));
                        Add(clear);
                    }
                    Add(Chrome.Section(T("tools.forms")));
                    Add(Chrome.ListButton(Icons.Form, T("form.prepare"), _main.OpenFormMode, null, T("form.prepareTip")));
                    if (editor.HasForm)
                    {
                        Add(Chrome.ListButton(Icons.Export, T("form.export"), () => _ = editor.ExportDataAsync(), null, T("form.exportTip")));
                        Add(Chrome.ListButton(Icons.Import, T("form.import"), () => _ = editor.ImportDataAsync(), null, T("form.importTip")));
                    }
                    Add(Chrome.ListButton(Icons.Flatten, T("flatten.tool"), () => _ = editor.AskFlattenAsync(), null, T("flatten.tip")));
                    Add(Chrome.Section(T("tools.certificate")));
                    Add(Chrome.ListButton(Icons.Shield, T("editor.tool.digital"), () => _ = editor.AskDigitalSignatureAsync(), ToolsPanel.Color(PdfTool.Sign), T("editor.tool.digitalTip")));
                    Add(Chrome.ListButton(Icons.Key, T("digital.createId") , () => _ = _main.CreateDigitalIdAsync(), null, T("digital.createIdTip")));
                    Add(Chrome.ListButton(Icons.ShieldCheck, T("signatures.panel"), () => doc!.ShowPanel(SidePanel.Signatures, toggle: false), null, T("signatures.panelTip")));
                    Add(Chrome.Section(T("tools.protect")));
                    AddEditTool(editor, EditTool.Redact, Icons.Redact, "editor.tool.redact");
                    Add(Chrome.ListButton(Icons.Search, T("redact.search"), () => _ = editor.AskRedactSearchAsync(), null, T("redact.searchTip")));
                    if (editor.PendingRedactions > 0)
                        Add(Chrome.ListButton(Icons.CheckMark, F("redact.apply", editor.PendingRedactions), () => _ = editor.ApplyRedactionsAsync(), null, T("redact.applyTip")));
                    Add(Chrome.ListButton(Icons.Sanitize, T("sanitize.tool"), () => _ = editor.AskSanitizeAsync(), null, T("sanitize.tip")));
                    Add(Chrome.ListButton(Icons.Attachment, T("attachments.add"), () => _ = editor.AddAttachmentsAsync(), null, T("attachments.addTip")));
                    Add(ToolButton(PdfTool.Protect));
                    Add(ToolButton(PdfTool.Unlock));
                    break;
            }
        }

        private void Add(Control c) => _content.Children.Add(c);

        private Control ToolButton(PdfTool tool) =>
            Chrome.ListButton(GeometryText(tool), Tools.Name(tool), () => _main.OpenTool(tool), Color(tool), Tools.Description(tool));

        /// <summary>Il simbolo dello strumento, come testo di geometria (lo stesso della home e del cerchio).</summary>
        private static string GeometryText(PdfTool tool) => tool switch
        {
            PdfTool.Edit => "M4,20 V16 L15,5 L19,9 L8,20 Z M13,7 L17,11",
            PdfTool.Sign => Icons.Signature,
            PdfTool.Organize => "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z",
            PdfTool.Merge => "M4,5 L10,12 M4,19 L10,12 M10,12 H20 M17,9 L20,12 L17,15",
            PdfTool.Split => "M4,12 H11 M11,12 L19,5 M11,12 L19,19 M15,5 H19 V9 M15,19 H19 V15",
            PdfTool.Compress => "M12,3 V10 M9,7 L12,10 L15,7 M12,21 V14 M9,17 L12,14 L15,17 M4,12 H20",
            PdfTool.ImagesToPdf => "M3,5 H21 V19 H3 Z M3,16 L8,11 L12,15 L15,12 L21,18 M16,8.5 A1.5,1.5 0 1 1 15.99,8.5",
            PdfTool.PdfToImages => "M13,21 H6 V3 H14 L18,7 V12 M14,3 V7 H18 M14,17 H22 M19,14 L22,17 L19,20",
            PdfTool.Protect => "M6,11 H18 V21 H6 Z M8,11 V8 A4,4 0 0 1 16,8 V11 M12,15 V17",
            PdfTool.Unlock => "M6,11 H18 V21 H6 Z M8,11 V8 A4,4 0 0 1 15.6,6.3 M12,15 V17",
            PdfTool.Comment => Icons.Comment,
            _ => "M4,8 V4 H8 M16,4 H20 V8 M20,16 V20 H16 M8,20 H4 V16 M8,9 H16 M12,9 V16",
        };

        private void AddEditTool(EditorWorkspace editor, EditTool tool, string icon, string key)
        {
            var button = Chrome.ListButton(icon, T(key), () => editor.SetTool(tool), null, T(key + "Tip"));
            if (editor.ActiveTool == tool)
            {
                button.Background = Chrome.AccentTint(36);
                button.FontWeight = FontWeight.SemiBold;
            }
            Add(button);
        }

        /// <summary>Intestazione, filigrana o sfondo: con il triangolino se il documento ne ha già (Aggiorna, Rimuovi).</summary>
        private void AddMark(EditorWorkspace editor, MarkKind kind, string icon)
        {
            string key = EditorWorkspace.MarkKey(kind);
            bool present = editor.Marks.ContainsKey(kind);
            Button? button = null;
            button = Chrome.ListButton(icon, T("marks.tool." + key) + (present ? " ▾" : "…"), () => editor.ShowMarkMenu(kind, button), null, T("marks.tip." + key));
            Add(button);
        }

        private void AddOpenHint(string text)
        {
            Add(new TextBlock { Text = text, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(10, 12, 10, 10) });
            var open = Ui.Button(T("cmd.open"), () => _main.PickAndOpen(), accent: true);
            open.Margin = new Thickness(10, 0);
            Add(open);
        }
    }
}

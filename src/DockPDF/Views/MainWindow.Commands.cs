using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using DockStudio.UI;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>I comandi della finestra: menu, scorciatoie da tastiera e ricerca dei comandi (Ctrl+K).</summary>
    public sealed partial class MainWindow
    {
        private bool HasDoc => ActiveEditor is { HasDocument: true };

        /// <summary>Tutti i comandi, una volta sola (le condizioni si valutano quando servono).</summary>
        internal IReadOnlyList<AppCommand> Commands()
        {
            if (_commands != null) return _commands;
            var e = (Func<EditorWorkspace>)(() => ActiveEditor!);
            Func<bool> doc = () => HasDoc;
            _commands = new List<AppCommand>
            {
                // File
                new("open", T("cmd.open"), "Ctrl+O", PickAndOpen),
                new("save", T("cmd.save"), "Ctrl+S", () => _ = e().SaveAsync(), doc),
                new("saveAs", T("cmd.saveAs"), "Ctrl+Shift+S", () => _ = e().SaveAsAsync(), doc),
                new("revert", T("cmd.revert"), null, () => _ = e().RevertAsync(), () => HasDoc && e().HasChanges),
                new("closeTab", T("cmd.closeTab"), "Ctrl+W", () => { if (_active is { IsHome: false } t) _ = CloseTabAsync(t); }, () => _active is { IsHome: false }),
                new("closeAll", T("cmd.closeAll"), "Ctrl+Shift+W", () => _ = CloseAllAsync(), () => _tabs.Any(t => !t.IsHome)),
                new("print", T("cmd.print"), "Ctrl+P", () => _ = PrintAsync(), doc),
                new("properties", T("cmd.properties"), "Ctrl+D", ShowProperties, doc),
                new("defaultApp", T("cmd.defaultApp"), null, MakeDefaultApp),
                new("exit", T("menu.exit"), "Ctrl+Q", ExitApp),

                // Modifica
                new("undo", T("editor.undo"), "Ctrl+Z", () => e().Undo(), () => HasDoc && e().CanUndo),
                new("copy", T("cmd.copy"), "Ctrl+C", () => _ = e().CopySelectionAsync(), () => HasDoc && e().Selection != null),
                new("selectAll", T("cmd.selectAll"), "Ctrl+A", () => e().SelectAllText(), doc),
                new("delete", T("cmd.deleteSelected"), null, () => e().DeleteSelected(), () => HasDoc && (e().SelectedIndex != null || e().SelectedLinkId != null || e().SelectedFieldId != null)),
                new("find", T("cmd.find"), "Ctrl+F", () => ActiveDocument?.ShowFind(), doc),
                new("findNext", T("reader.findNext"), "F3", () => e().NextMatch(1), () => HasDoc && e().Matches.Count > 0),
                new("findPrevious", T("reader.findPrevious"), "Shift+F3", () => e().NextMatch(-1), () => HasDoc && e().Matches.Count > 0),
                new("editText", T("editor.tool.editText"), null, () => { SetMode(ToolMode.Edit); e().SetTool(EditTool.EditText); }, doc),
                new("addText", T("editor.tool.text"), null, () => { SetMode(ToolMode.Edit); e().SetTool(EditTool.Text); }, doc),
                new("addImage", T("editor.tool.image"), null, () => { SetMode(ToolMode.Edit); e().SetTool(EditTool.Image); }, doc),
                new("replace", T("replace.title") + "…", "Ctrl+Shift+H", () => _ = e().AskReplaceAsync(), doc),
                new("link", T("editor.tool.link"), null, () => { SetMode(ToolMode.Edit); e().SetTool(EditTool.Link); }, doc),
                new("linksFromUrls", T("links.fromUrls"), null, () => _ = e().CreateLinksFromUrlsAsync(), doc),
                new("removeLinks", T("links.removeAll"), null, () => e().RemoveAllLinks(), () => HasDoc && e().EditLinks.Count > 0),
                new("headerFooter", T("marks.tool.headerFooter") + "…", null, () => { SetMode(ToolMode.Edit); e().ShowMarkMenu(Engine.MarkKind.HeaderFooter, null); }, doc),
                new("watermark", T("marks.tool.watermark") + "…", null, () => { SetMode(ToolMode.Edit); e().ShowMarkMenu(Engine.MarkKind.Watermark, null); }, doc),
                new("background", T("marks.tool.background") + "…", null, () => { SetMode(ToolMode.Edit); e().ShowMarkMenu(Engine.MarkKind.Background, null); }, doc),
                new("crop", T("editor.tool.crop"), null, () => { SetMode(ToolMode.Edit); e().SetTool(EditTool.Crop); }, doc),
                new("highlight", T("editor.tool.highlight"), null, () => e().SetTool(EditTool.Highlight), doc),
                new("pen", T("editor.tool.pen"), null, () => e().SetTool(EditTool.Pen), doc),
                new("note", T("editor.tool.note"), null, () => e().SetTool(EditTool.Note), doc),
                new("underline", T("editor.tool.underline"), null, () => e().SetTool(EditTool.Underline), doc),
                new("strikeOut", T("editor.tool.strikeOut"), null, () => e().SetTool(EditTool.StrikeOut), doc),
                new("squiggly", T("editor.tool.squiggly"), null, () => e().SetTool(EditTool.Squiggly), doc),
                new("textBox", T("editor.tool.textBox"), null, () => { SetMode(ToolMode.Comment); e().SetTool(EditTool.TextBox); }, doc),
                new("stamp", T("editor.tool.stamp"), null, () => { SetMode(ToolMode.Comment); e().ShowStampMenu(null); }, doc),
                new("clearForm", T("cmd.clearForm"), null, () => e().ClearForm(), () => HasDoc && e().HasForm),

                // Visualizza
                new("palette", T("palette.button"), "Ctrl+K", _palette.Show),
                new("single", T("cmd.singlePage"), null, () => e().SetLayout(PageMode.Single, e().Continuous), doc, () => HasDoc && e().Mode == PageMode.Single),
                new("two", T("cmd.twoPages"), null, () => e().SetLayout(PageMode.Two, e().Continuous), doc, () => HasDoc && e().Mode == PageMode.Two),
                new("continuous", T("cmd.continuous"), null, () => e().SetLayout(e().Mode, !e().Continuous), doc, () => HasDoc && e().Continuous),
                new("cover", T("cmd.cover"), null, () => e().SetLayout(e().Mode, e().Continuous, !e().Cover), () => HasDoc && e().Mode == PageMode.Two, () => HasDoc && e().Cover),
                new("fitWidth", T("cmd.fitWidth"), "Ctrl+D2", () => e().FitWidth(), doc),
                new("fitPage", T("cmd.fitPage"), "Ctrl+D0", () => e().FitPage(), doc),
                new("actualSize", T("cmd.actualSize"), "Ctrl+D1", () => e().SetZoom(EditorWorkspace.ActualSize), doc),
                new("zoomIn", T("cmd.zoomIn"), "Ctrl+OemPlus", () => e().ZoomIn(), doc),
                new("zoomOut", T("cmd.zoomOut"), "Ctrl+OemMinus", () => e().ZoomOut(), doc),
                new("goToPage", T("cmd.goToPage"), "Ctrl+Shift+N", () => ActiveDocument?.FocusPageBox(), doc),
                new("firstPage", T("cmd.firstPage"), null, () => e().GoToPage(0), doc),
                new("previousPage", T("cmd.previousPage"), null, () => e().PreviousPage(), doc),
                new("nextPage", T("cmd.nextPage"), null, () => e().NextPage(), doc),
                new("lastPage", T("cmd.lastPage"), null, () => e().GoToPage(e().PageCount - 1), doc),
                new("readMode", T("cmd.readMode"), "Ctrl+H", ToggleReadMode, null, () => _readMode),
                new("fullScreen", T("cmd.fullScreen"), "Ctrl+L", ToggleFullScreen, null, () => WindowState == WindowState.FullScreen),
                new("toolsPanel", T("cmd.toolsPanel"), "Shift+F4", ToggleToolsPanel, null, () => _toolsPanel.IsVisible),
                new("sidePanel", T("cmd.sidePanel"), "F4", () => ActiveDocument?.ShowPanel(ActiveDocument.Panel == SidePanel.None ? SidePanel.Pages : SidePanel.None, toggle: false), doc, () => ActiveDocument?.Panel is { } p && p != SidePanel.None),
                new("comments", T("comments.panel"), "Ctrl+M", () => ActiveDocument?.ShowPanel(SidePanel.Comments), doc, () => ActiveDocument?.Panel == SidePanel.Comments),
                new("hideComments", T("comments.hideAll"), null, () => e().SetCommentsHidden(!e().CommentsHidden), doc, () => HasDoc && e().CommentsHidden),
                new("thumbnails", T("reader.pages"), null, () => ActiveDocument?.ShowPanel(SidePanel.Pages), doc, () => ActiveDocument?.Panel == SidePanel.Pages),
                new("bookmarks", T("reader.bookmarks"), null, () => ActiveDocument?.ShowPanel(SidePanel.Bookmarks), doc, () => ActiveDocument?.Panel == SidePanel.Bookmarks),
                new("attachments", T("reader.attachments"), null, () => ActiveDocument?.ShowPanel(SidePanel.Attachments), doc, () => ActiveDocument?.Panel == SidePanel.Attachments),
                new("selectTool", T("quick.select"), "V", () => e().SetTool(EditTool.Select), doc, () => HasDoc && e().ActiveTool == EditTool.Select),
                new("handTool", T("quick.hand"), "H", () => e().SetTool(EditTool.Hand), doc, () => HasDoc && e().ActiveTool == EditTool.Hand),

                // Firma
                new("signHand", T("editor.tool.signature"), null, () => { SetMode(ToolMode.Sign); e().ShowSignatureMenu(null); }, doc),
                new("signDigital", T("editor.tool.digital"), null, () => { SetMode(ToolMode.Sign); _ = e().AskDigitalSignatureAsync(); }, doc),
                new("initials", T("editor.tool.initials"), null, () => { SetMode(ToolMode.Sign); e().ShowInitialsMenu(null); }, doc),
                new("fillDate", T("editor.tool.date"), null, () => { SetMode(ToolMode.Sign); e().SetTool(EditTool.Date); }, doc),
                new("fillCheck", T("editor.tool.check"), null, () => { SetMode(ToolMode.Sign); e().SetTool(EditTool.Check); }, doc),
                new("fillCross", T("editor.tool.cross"), null, () => { SetMode(ToolMode.Sign); e().SetTool(EditTool.Cross); }, doc),
                new("createId", T("digital.createId"), null, () => _ = CreateDigitalIdAsync()),
                new("signatures", T("signatures.panel"), null, () => ActiveDocument?.ShowPanel(SidePanel.Signatures), doc, () => ActiveDocument?.Panel == SidePanel.Signatures),
                new("prepareForm", T("form.prepare"), null, OpenFormMode),
                new("redact", T("editor.tool.redact"), null, () => { SetMode(ToolMode.Sign); e().SetTool(EditTool.Redact); }, doc),
                new("redactSearch", T("redact.search"), null, () => _ = e().AskRedactSearchAsync(), doc),
                new("applyRedactions", T("redact.applyMenu"), null, () => _ = e().ApplyRedactionsAsync(), () => HasDoc && e().PendingRedactions > 0),
                new("sanitize", T("sanitize.tool"), null, () => _ = e().AskSanitizeAsync(), doc),
                new("addAttachment", T("attachments.add"), null, () => _ = e().AddAttachmentsAsync(), doc),
                new("detectFields", T("form.detect"), null, () => { OpenFormMode(); _ = e().DetectFieldsAsync(); }, doc),
                new("flatten", T("flatten.tool"), null, () => _ = e().AskFlattenAsync(), doc),
                new("exportData", T("form.export"), null, () => _ = e().ExportDataAsync(), () => HasDoc && e().HasForm),
                new("importData", T("form.import"), null, () => _ = e().ImportDataAsync(), () => HasDoc && e().HasForm),
                new("mergeData", T("form.merge"), null, () => _ = ActiveEditor?.MergeDataAsync(), () => ActiveEditor != null),

                // Finestra
                new("home", T("tabs.home"), null, ShowHome),
                new("nextTab", T("cmd.nextTab"), "Ctrl+Tab", () => CycleTab(1)),
                new("previousTab", T("cmd.previousTab"), "Ctrl+Shift+Tab", () => CycleTab(-1)),
                new("modeAll", T("mode.allTools"), null, () => SetMode(ToolMode.AllTools)),
                new("modeEdit", T("mode.edit"), null, () => SetMode(ToolMode.Edit)),
                new("modeConvert", T("mode.convert"), null, () => SetMode(ToolMode.Convert)),
                new("modeSign", T("mode.sign"), null, () => SetMode(ToolMode.Sign)),
                new("modeComment", T("tool.comment.name"), null, () => OpenTool(PdfTool.Comment)),
                new("modeForm", T("form.prepare"), null, OpenFormMode),
                new("radial", T("menu.radial"), null, () => App.Current?.ShowRadial()),

                // Aiuto
                new("shortcuts", T("cmd.shortcuts"), "F1", ShowShortcuts),
                new("updates", T("menu.checkUpdates"), null, () => CheckForUpdates(manual: true)),
                new("about", F("menu.about", "DockPDF"), null, ShowAbout),
            };
            // ogni strumento, anche dalla ricerca dei comandi
            foreach (var tool in Tools.All)
                _commands.Add(new AppCommand("tool." + Tools.Key(tool), Tools.Name(tool), null, () => OpenTool(tool)));
            return _commands;
        }

        private AppCommand Command(string id) => Commands().First(c => c.Id == id);

        /// <summary>I file recenti come comandi, per la ricerca (Ctrl+K).</summary>
        private IEnumerable<AppCommand> RecentCommands() =>
            RecentFiles.All.Take(15).Select(p => new AppCommand("recent:" + p, F("palette.recent", Path.GetFileName(p)), null, () => OpenFiles(new[] { p })));

        // ---- Menu ---------------------------------------------------------------------------------------

        /// <summary>La struttura dei menu: id dei comandi, "-" per i separatori, "&gt;nome" per i sottomenu.</summary>
        private static readonly (string Key, string[] Items)[] MenuLayout =
        {
            ("menu.file", new[] { "open", ">recent", "-", "save", "saveAs", "revert", "-", "closeTab", "closeAll", "-", "print", "properties", "-",
                "tool.imagesToPdf", "tool.merge", "tool.pdfToImages", "tool.compress", "tool.protect", "tool.unlock", "-", "defaultApp", "exit" }),
            ("menu.edit", new[] { "undo", "-", "copy", "selectAll", "delete", "-", "find", "findNext", "findPrevious", "replace", "-", "editText", "addText", "addImage", "link", "linksFromUrls", "removeLinks", "-", "headerFooter", "watermark", "background", "crop", "-", "note", "highlight", "underline", "strikeOut", "squiggly", "textBox", "stamp", "pen", "-",
                "tool.organize", "tool.split", "tool.ocr", "-", "clearForm", ">preferences" }),
            ("menu.view", new[] { "palette", "-", "single", "two", "continuous", "cover", "-", "fitWidth", "fitPage", "actualSize", "zoomIn", "zoomOut", "-",
                "goToPage", "firstPage", "previousPage", "nextPage", "lastPage", "-", "readMode", "fullScreen", "-", "toolsPanel", "sidePanel", "comments", "thumbnails", "bookmarks", "attachments", "signatures", "hideComments", "-",
                "selectTool", "handTool" }),
            ("menu.sign", new[] { "signHand", "initials", "fillDate", "fillCheck", "fillCross", "-", "signDigital", "createId", "signatures", "-",
                "prepareForm", "detectFields", "clearForm", "exportData", "importData", "mergeData", "flatten", "-",
                "redact", "redactSearch", "applyRedactions", "sanitize", "addAttachment", "tool.protect", "tool.unlock" }),
            ("menu.window", new[] { "home", "nextTab", "previousTab", "-", ">tabs", "-", "modeAll", "modeEdit", "modeConvert", "modeSign", "modeComment", "modeForm", "-", "radial" }),
            ("menu.help", new[] { "shortcuts", "-", "updates", "about" }),
        };

        private void RebuildMenu()
        {
            _menu.Items.Clear();
            foreach (var (key, items) in MenuLayout)
            {
                var top = new MenuItem { Header = T(key), Padding = new Thickness(10, 4) };
                top.Items.Add(new MenuItem { Header = "…" });
                var layout = items;
                // si riempie all'apertura, così abilitati e spunte sono quelli del momento
                top.SubmenuOpened += (_, _) => Fill(top, layout);
                _menu.Items.Add(top);
            }
        }

        private void Fill(MenuItem top, string[] items)
        {
            top.Items.Clear();
            foreach (var id in items)
            {
                if (id == "-") top.Items.Add(new Separator());
                else if (id == ">recent") top.Items.Add(RecentMenu());
                else if (id == ">tabs") foreach (var item in TabItems()) top.Items.Add(item);
                else if (id == ">preferences") top.Items.Add(PreferencesMenu());
                else top.Items.Add(Item(Command(id)));
            }
        }

        private static MenuItem Item(AppCommand c)
        {
            var item = new MenuItem
            {
                Header = c.Label,
                IsEnabled = c.IsEnabled,
                InputGesture = c.KeyGesture,
            };
            if (c.Checked != null)
            {
                item.ToggleType = MenuItemToggleType.CheckBox;
                item.IsChecked = c.Checked();
            }
            item.Click += (_, _) => c.Run();
            return item;
        }

        private MenuItem RecentMenu()
        {
            var menu = new MenuItem { Header = T("cmd.openRecent") };
            var files = RecentFiles.All.Where(File.Exists).Take(15).ToList();
            foreach (var path in files)
            {
                var item = new MenuItem { Header = Path.GetFileName(path) };
                ToolTip.SetTip(item, path);
                item.Click += (_, _) => OpenFiles(new[] { path });
                menu.Items.Add(item);
            }
            if (files.Count == 0) menu.Items.Add(new MenuItem { Header = T("home.recentEmpty"), IsEnabled = false });
            else
            {
                menu.Items.Add(new Separator());
                var clear = new MenuItem { Header = T("home.clearRecent") };
                clear.Click += (_, _) => RecentFiles.Clear();
                menu.Items.Add(clear);
            }
            return menu;
        }

        private IEnumerable<MenuItem> TabItems()
        {
            foreach (var t in _tabs.Where(t => !t.IsHome))
            {
                var entry = t;
                yield return new MenuItem
                {
                    Header = t.Document?.Title ?? (t.Tool != null ? Tools.Name(t.Tool.Tool) : ""),
                    ToggleType = MenuItemToggleType.Radio,
                    IsChecked = t == _active,
                }.Also(m => m.Click += (_, _) => Activate(entry));
            }
        }

        /// <summary>Le voci della vista (pagina singola, due pagine, continuo, copertina) per la colonna di destra.</summary>
        internal IEnumerable<MenuItem> LayoutMenuItems() => new[] { "single", "two", "continuous", "cover" }.Select(id => Item(Command(id)));

        /// <summary>Le impostazioni: l'ingranaggio in alto e Modifica ▸ Preferenze.</summary>
        private MenuFlyout BuildSettingsMenu()
        {
            var flyout = new MenuFlyout();
            flyout.Opening += (_, _) =>
            {
                flyout.Items.Clear();
                foreach (var item in PreferenceItems()) flyout.Items.Add(item);
            };
            flyout.Items.Add(new MenuItem { Header = "…" });
            return flyout;
        }

        private MenuItem PreferencesMenu()
        {
            var menu = new MenuItem { Header = T("cmd.preferences") };
            foreach (var item in PreferenceItems()) menu.Items.Add(item);
            return menu;
        }

        private IEnumerable<Control> PreferenceItems()
        {
            var appearance = new MenuItem { Header = T("menu.appearance") };
            foreach (var a in Enum.GetValues<Appearance>())
            {
                var item = new MenuItem
                {
                    Header = T("appearance." + a.ToString().ToLowerInvariant()),
                    ToggleType = MenuItemToggleType.Radio,
                    IsChecked = App.Settings.Appearance == a.ToString(),
                };
                item.Click += (_, _) =>
                {
                    App.Settings.Appearance = a.ToString();
                    DockTheme.SetAppearance(Application.Current!, a);
                    App.SettingsStore.Save(App.Settings);
                };
                appearance.Items.Add(item);
            }
            yield return appearance;
            var tray = new MenuItem
            {
                Header = T("menu.keepInTray"),
                ToggleType = MenuItemToggleType.CheckBox,
                IsChecked = App.Settings.KeepInTray,
            };
            tray.Click += (_, _) =>
            {
                App.Settings.KeepInTray = !App.Settings.KeepInTray;
                App.SettingsStore.Save(App.Settings);
                SetStatus(T(App.Settings.KeepInTray ? "status.trayOn" : "status.trayOff"));
            };
            yield return tray;
            var privacy = new MenuItem { Header = T("menu.privacy") };
            privacy.Click += async (_, _) => await AskPrivacy();
            yield return privacy;
            yield return Item(Command("defaultApp"));
            yield return new Separator();
            yield return Item(Command("updates"));
            yield return Item(Command("about"));
            yield return new Separator();
            yield return Item(Command("exit"));
        }

        // ---- Tastiera -----------------------------------------------------------------------------------

        private static readonly HashSet<Key> EditingKeys = new() { Key.C, Key.A, Key.Z, Key.X, Key.V, Key.Y, Key.Home, Key.End };

        private void OnKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                if (_palette.IsVisible) return; // la gestisce la ricerca dei comandi
                if (WindowState == WindowState.FullScreen) { ToggleFullScreen(); e.Handled = true; return; }
                if (_readMode) { SetReadMode(false); e.Handled = true; return; }
                if (ActiveDocument is { FindVisible: true } d && e.Source is not TextBox) { d.HideFind(); e.Handled = true; return; }
                return;
            }
            // mentre si scrive in un campo, le scorciatoie di scrittura (e i tasti senza Ctrl) restano al campo
            bool typing = e.Source is TextBox || ActiveEditor?.IsTyping == true;
            bool ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
            if (typing && (!ctrl || EditingKeys.Contains(e.Key))) return;
            // V e H (strumenti) solo sulle pagine
            if (!ctrl && e.KeyModifiers == KeyModifiers.None && e.Key is Key.V or Key.H && e.Source is not EditorWorkspace and not EditLayer and not ScrollViewer and not Window) return;

            foreach (var c in Commands())
            {
                if (c.KeyGesture is not { } g || !g.Matches(e)) continue;
                // senza testo selezionato, Ctrl+C non fa niente (e lascia stare il resto)
                if (!c.IsEnabled) return;
                c.Run();
                e.Handled = true;
                return;
            }
            // anche Ctrl + "+" del tastierino
            if (ctrl && e.Key == Key.Add && HasDoc) { ActiveEditor!.ZoomIn(); e.Handled = true; }
            else if (ctrl && e.Key == Key.Subtract && HasDoc) { ActiveEditor!.ZoomOut(); e.Handled = true; }
        }

        private void ShowShortcuts() => _ = new ShortcutsWindow(Commands()).ShowDialog(this);

        /// <summary>Apre le impostazioni di Windows per scegliere DockPDF come programma dei PDF.</summary>
        private void MakeDefaultApp()
        {
            try { Shell.Open("ms-settings:defaultapps?registeredAppUser=DockPDF"); }
            catch (Exception) { try { Shell.Open("ms-settings:defaultapps"); } catch (Exception) { /* niente */ } }
            ShowToast(T("cmd.defaultAppHint"));
        }
    }

    internal static class ObjectExtensions
    {
        public static T Also<T>(this T value, Action<T> action)
        {
            action(value);
            return value;
        }
    }
}

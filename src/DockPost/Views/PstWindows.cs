using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using DockPost.Engine;
using DockPost.Mail;
using DockStudio.Core.Localization;

namespace DockPost.Views
{
    /// <summary>Base delle finestre di esportazione e importazione: una pagina alla volta, con l'avanzamento e Annulla.</summary>
    public abstract class PstWindow : DockStudio.UI.Windows.DockWindow
    {
        protected static new string T(string key) => DockPost.Text.T(key);
        protected static new string F(string key, params object?[] args) => DockPost.Text.F(key, args);
        protected static string N(int n) => n.ToString("N0", Languages.Culture);

        public static FilePickerFileType FileType => new(DockPost.Text.T("pst.fileType")) { Patterns = new[] { "*.pst" } };

        protected readonly MailSession Mail;
        private readonly ProgressBar _bar = new() { Minimum = 0, Maximum = 1, Height = 14, MinHeight = 14 };
        private readonly TextBlock _phase = new() { TextWrapping = TextWrapping.Wrap };
        private CancellationTokenSource? _running;
        private bool _closeAfter;
        private long _lastReport;

        protected PstWindow(MailSession mail) : base(AppInfo.Branding)
        {
            Mail = mail;
            Icon = AppInfo.Icon;
            Width = 600;
            Closing += (_, e) =>
            {
                // si chiude quando il lavoro si è davvero fermato (e il file provvisorio è stato tolto)
                if (_running == null) return;
                e.Cancel = true;
                _closeAfter = true;
                _running.Cancel();
            };
        }

        /// <summary>Cambia pagina: prima svuota quella di adesso, così i controlli che tornano (elenco, barra) si possono rimettere.</summary>
        protected new void SetBody(params Control[] children)
        {
            if (Content is ScrollViewer { Content: Panel old }) old.Children.Clear();
            base.SetBody(children);
        }

        internal bool IsWorking => _running != null;

        /// <summary>Mostra l'avanzamento ed esegue; false se si è annullato o non è riuscito (allora decide la pagina di errore).</summary>
        protected async Task<bool> Work(string title, Func<IProgress<PstProgress>, CancellationToken, Task> action, Action<Exception?> failed)
        {
            var cancel = ButtonFor(T("common.cancel"), () => { });
            _phase.Text = "";
            _bar.Value = 0;
            SetBody(Text(title, "heading"), _phase, _bar, Buttons(cancel));
            using var source = new CancellationTokenSource();
            _running = source;
            cancel.Click += (_, _) => { cancel.IsEnabled = false; source.Cancel(); };
            Exception? error = null;
            bool done = false;
            try
            {
                await action(new Reporter(this), source.Token);
                done = true;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { error = ex; }
            finally { _running = null; }
            if (_closeAfter) { Close(); return false; }
            if (!done) failed(error);
            return done;
        }

        private void Show(PstProgress p)
        {
            _bar.IsIndeterminate = p.Phase == PstPhase.Closing;
            _bar.Maximum = Math.Max(1, p.Total);
            _bar.Value = p.Done;
            _phase.Text = F("pst.phase" + p.Phase, N(p.Done), N(p.Total));
        }

        private sealed class Reporter(PstWindow window) : IProgress<PstProgress>
        {
            public void Report(PstProgress value)
            {
                // qualche aggiornamento al secondo basta: con decine di migliaia di mail non si riempie la coda
                long now = Environment.TickCount64;
                if (value.Phase != PstPhase.Closing && value.Done < value.Total && now - Interlocked.Read(ref window._lastReport) < 60) return;
                Interlocked.Exchange(ref window._lastReport, now);
                Dispatcher.UIThread.Post(() => window.Show(value));
            }
        }

        protected static string Explain(Exception ex) => ex switch
        {
            PstException { TooOld: true } => T("pst.tooOld"),
            PstException => T("pst.notPst"),
            IOException or UnauthorizedAccessException => F("pst.fileError", ex.Message),
            _ => MainWindow.Explain(ex),
        };

        protected void ShowError(string title, Exception ex) =>
            SetBody(Text(title, "heading"), Text(Explain(ex)), Buttons(ButtonFor(T("common.close"), Close, accent: true)));

        /// <summary>Elenco di cartelle da spuntare: la spunta di una cartella vale anche per quelle che contiene.</summary>
        protected sealed class FolderChecks<TKey> where TKey : notnull
        {
            public readonly List<(TKey Key, string Path, CheckBox Box, TextBlock Count)> Rows = new();
            private readonly StackPanel _panel = new() { Spacing = 0 };
            private bool _cascading;
            public event Action? Changed;

            public Control View => new Border
            {
                Child = new ScrollViewer { Content = _panel, Height = 210, Padding = new Thickness(10, 6) }, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6),
                [!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("DockLine"),
            };

            public void Clear() { Rows.Clear(); _panel.Children.Clear(); }

            /// <summary><paramref name="path"/> con "/" tra i livelli.</summary>
            public void Add(TKey key, string path, string name, string count, bool on)
            {
                var number = new TextBlock { Text = count, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 4, 0) };
                var box = new CheckBox { Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis }, IsChecked = on, MinHeight = 28, Padding = new Thickness(8, 2) };
                var row = new DockPanel { Margin = new Thickness(18 * path.Count(c => c == '/'), 0, 0, 0) };
                DockPanel.SetDock(number, Dock.Right);
                row.Children.Add(number);
                row.Children.Add(box);
                box.IsCheckedChanged += (_, _) =>
                {
                    if (_cascading) return;
                    _cascading = true;
                    foreach (var r in Rows.Where(r => r.Path.StartsWith(path + "/", StringComparison.Ordinal))) r.Box.IsChecked = box.IsChecked;
                    _cascading = false;
                    Changed?.Invoke();
                };
                Rows.Add((key, path, box, number));
                _panel.Children.Add(row);
            }

            public List<TKey> Chosen => Rows.Where(r => r.Box.IsChecked == true).Select(r => r.Key).ToList();
        }
    }

    /// <summary>
    /// Esporta in un file PST: che cosa, poi se lasciare le mail o eliminarle per sempre. L'eliminazione si chiede solo
    /// dopo aver scritto e ricontrollato il file, con il numero esatto delle mail.
    /// </summary>
    public sealed class ExportPstWindow : PstWindow
    {
        private static readonly int[] Months = { 0, 6, 12, 24, 36, 60 };

        private readonly List<Account> _accounts;
        private readonly ComboBox _account = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly ComboBox _period = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
        private readonly FolderChecks<long> _folders = new();
        private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
        private readonly RadioButton _keep = new() { GroupName = "pst", IsChecked = true }, _delete = new() { GroupName = "pst" };
        private readonly TextBlock _offline = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted" }, FontSize = 12 };
        private readonly Button _go;
        private readonly Control[] _form;

        public ExportPstWindow(MailSession mail, Account account) : base(mail)
        {
            Title = T("pst.exportTitle");
            _accounts = mail.Accounts.All.ToList();
            _account.ItemsSource = _accounts.Select(a => a.Local ? a.Label + " · " + T("archive.local") : a.Label).ToList();
            _account.SelectedIndex = Math.Max(0, _accounts.FindIndex(a => a.Id == account.Id));
            _period.ItemsSource = Months.Select(m => T(m == 0 ? "pst.periodAll" : "pst.period" + m)).ToList();
            _period.SelectedIndex = 0;
            _keep.Content = Option(T("pst.keep"), T("pst.keepText"));
            _delete.Content = Option(T("pst.delete"), T("pst.deleteText"));
            _go = ButtonFor(T("pst.chooseFile"), async () => await Choose(), accent: true);
            _form = new Control[]
            {
                Text(T("pst.exportTitle"), "heading"),
                Field(T("pst.account"), _account), Field(T("pst.folders"), _folders.View), Field(T("pst.period"), _period),
                _summary, new StackPanel { Spacing = 8, Children = { _keep, _delete, _offline } },
                Buttons(ButtonFor(T("common.cancel"), Close), _go),
            };
            _account.SelectionChanged += (_, _) => FillFolders();
            _period.SelectionChanged += (_, _) => Count();
            _folders.Changed += Count;
            FillFolders();
            SetBody(_form);
        }

        private static StackPanel Field(string label, Control control) => new() { Spacing = 5, Children = { Text(label, "muted"), control } };

        private static StackPanel Option(string title, string text) => new()
        {
            Spacing = 1, Children = { new TextBlock { Text = title, FontWeight = FontWeight.SemiBold }, new TextBlock { Text = text, Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap } },
        };

        private Account Current => _accounts[Math.Max(0, _account.SelectedIndex)];
        private DateTimeOffset? Before => Months[Math.Max(0, _period.SelectedIndex)] is > 0 and var m ? new DateTimeOffset(DateTime.Today.AddMonths(-m)) : null;

        private void FillFolders()
        {
            _folders.Clear();
            var all = Mail.Store.Folders(Current.Id);
            foreach (var f in all.Where(f => f.Kind != FolderKind.Outbox))
                _folders.Add(f.Id, MailSession.PstPath(f, all, MainWindow.FolderTitle), MainWindow.FolderTitle(f), "", f.Kind is not FolderKind.Trash and not FolderKind.Junk);
            // le mail in attesa di andare sul server si eliminano solo quando il server c'è
            bool offline = Mail.WorkOffline && !Current.Local;
            _delete.IsEnabled = !offline;
            if (offline) _keep.IsChecked = true;
            _offline.IsVisible = !Current.Local;
            _offline.Text = offline ? T("pst.deleteOffline") : T("pst.onlySynced");
            Count();
        }

        private void Count()
        {
            var sizes = Mail.Store.FolderSizes(Current.Id, Before);
            foreach (var r in _folders.Rows) r.Count.Text = N(sizes.TryGetValue(r.Key, out var s) ? s.Count : 0);
            var chosen = _folders.Chosen.Where(sizes.ContainsKey).Select(id => sizes[id]).ToList();
            int count = chosen.Sum(c => c.Count);
            _summary.Text = count == 0 ? T("pst.nothing") : F("pst.summary", N(count), ReadingPane.FormatSize(chosen.Sum(c => c.Size)));
            _go.IsEnabled = count > 0;
        }

        private async Task Choose()
        {
            var name = new string(Current.Label.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray());
            var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = T("pst.exportTitle"), DefaultExtension = "pst", SuggestedFileName = $"{name} {DateTime.Today:yyyy-MM-dd}.pst",
                FileTypeChoices = new[] { FileType }, ShowOverwritePrompt = true,
            });
            if (file?.TryGetLocalPath() is { } path) await Export(path);
        }

        internal async Task Export(string path)
        {
            var account = Current;
            bool delete = _delete.IsChecked == true;
            PstExportOutcome? result = null;
            if (!await Work(T("pst.exporting"), async (progress, cancel) =>
                    result = await Mail.ExportPstAsync(account, _folders.Chosen, Before, path, MainWindow.FolderTitle, progress, cancel),
                    ex => { if (ex == null) SetBody(_form); else ShowError(T("pst.exportFailed"), ex); })) return;
            ShowResult(result!, delete);
        }

        private void ShowResult(PstExportOutcome result, bool delete)
        {
            int lost = result.Written - result.Verified.Count;
            var lines = new List<Control>
            {
                Text(T(lost == 0 && result.Missing == 0 ? "pst.exported" : "pst.exportedPart"), "heading"),
                Text(F("pst.exportedText", N(result.Written), string.Join("\n", result.Files))),
                Text(lost == 0 ? T("pst.checkedAll") : F("pst.checkedPart", N(lost))),
            };
            if (result.Missing > 0) lines.Add(Text(F("pst.missing", N(result.Missing))));
            var show = ButtonFor(T("pst.showFile"), () => { try { Shell.ShowInFolder(result.Files[0]); } catch (Exception) { } });
            if (!delete || result.Verified.Count == 0)
            {
                lines.Add(Buttons(show, ButtonFor(T("common.close"), Close, accent: true)));
                SetBody(lines.ToArray());
                return;
            }
            lines.Add(Card(new StackPanel
            {
                Spacing = 6,
                Children = { new TextBlock { Text = F("pst.confirmTitle", N(result.Verified.Count)), FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap }, Text(T("pst.confirmText")) },
            }));
            lines.Add(Buttons(show, ButtonFor(T("pst.dontDelete"), Close), DeleteButton = ButtonFor(F("pst.confirmButton", N(result.Verified.Count)), async () => await Delete(result), accent: true)));
            SetBody(lines.ToArray());
        }

        internal Button? DeleteButton { get; private set; }

        internal async Task Delete(PstExportOutcome result)
        {
            int gone = 0;
            var file = result.Files[0];
            if (!await Work(T("pst.deleting"), async (progress, cancel) => gone = await Mail.DeleteExportedAsync(result, progress, cancel), ex =>
                {
                    if (ex != null) { ShowError(T("pst.deleteFailed"), ex); return; }
                    SetBody(Text(T("pst.deleteStopped"), "heading"), Text(F("pst.deleteStoppedText", file)), Buttons(ButtonFor(T("common.close"), Close, accent: true)));
                })) return;
            var lines = new List<Control> { Text(T("pst.deleted"), "heading"), Text(F("pst.deletedText", N(gone), file)) };
            if (gone < result.Verified.Count) lines.Add(Text(F("pst.deletedPart", N(result.Verified.Count - gone))));
            lines.Add(Buttons(ButtonFor(T("common.close"), Close, accent: true)));
            SetBody(lines.ToArray());
        }

        internal ComboBox PeriodForChecks => _period;
        internal RadioButton DeleteForChecks => _delete;
        internal string SummaryForChecks => _summary.Text ?? "";
        internal IReadOnlyList<(string Path, CheckBox Box)> FoldersForChecks => _folders.Rows.Select(r => (r.Path, r.Box)).ToList();
    }

    /// <summary>Importa un file PST in un archivio che sta solo su questo computer.</summary>
    public sealed class ImportPstWindow : PstWindow
    {
        private readonly string _path;
        private readonly FolderChecks<string> _folders = new();
        private readonly TextBox _name = new();
        private readonly TextBlock _summary = new() { TextWrapping = TextWrapping.Wrap };
        private readonly Button _go;
        private Control[] _form = Array.Empty<Control>();
        private Dictionary<string, int> _counts = new();

        public ImportPstWindow(MailSession mail, string path) : base(mail)
        {
            _path = path;
            Title = T("pst.importTitle");
            _name.Text = Path.GetFileNameWithoutExtension(path);
            _go = ButtonFor(T("pst.import"), async () => await Import(), accent: true);
            _folders.Changed += Count;
            _name.TextChanged += (_, _) => Count();
            SetBody(Text(T("pst.importTitle"), "heading"), Text(T("pst.opening")), new ProgressBar { IsIndeterminate = true });
            Opened += async (_, _) => await Read();
        }

        /// <summary>Le cartelle sono pronte (o il file non si apre).</summary>
        internal bool Ready { get; private set; }

        private async Task Read()
        {
            List<(string Path, string Name, int Count)> found;
            try
            {
                found = await Task.Run(() =>
                {
                    using var reader = new PstReader(_path);
                    return reader.Folders().Select(f => (f.Path, f.Name, f.Count)).ToList();
                });
            }
            catch (Exception ex) { ShowError(T("pst.openFailed"), ex); Ready = true; return; }

            _counts = found.GroupBy(f => f.Path).ToDictionary(g => g.Key, g => g.Sum(f => f.Count));
            foreach (var path in _counts.Keys.ToList())
            {
                // le cartelle vuote si mostrano solo se ne contengono di piene
                if (_counts[path] == 0 && !_counts.Any(c => c.Value > 0 && c.Key.StartsWith(path + "/", StringComparison.Ordinal))) continue;
                bool trash = MailClient.KindFromName(path.Split('/')[0]) is FolderKind.Trash or FolderKind.Junk;
                _folders.Add(path, path, path[(path.LastIndexOf('/') + 1)..], N(_counts[path]), !trash);
            }
            if (_folders.Rows.Count == 0)
            {
                SetBody(Text(T("pst.importTitle"), "heading"), Text(T("pst.empty")), Buttons(ButtonFor(T("common.close"), Close, accent: true)));
                Ready = true;
                return;
            }
            _form = new Control[]
            {
                Text(T("pst.importTitle"), "heading"),
                Text(_path, "muted"),
                new StackPanel { Spacing = 5, Children = { Text(T("pst.importFolders"), "muted"), _folders.View } },
                new StackPanel { Spacing = 5, Children = { Text(T("pst.archiveName"), "muted"), _name } },
                Text(T("pst.importWhere"), "muted"),
                _summary, Buttons(ButtonFor(T("common.cancel"), Close), _go),
            };
            Count();
            SetBody(_form);
            Ready = true;
        }

        private void Count()
        {
            int count = _folders.Chosen.Sum(p => _counts.TryGetValue(p, out var n) ? n : 0);
            var name = (_name.Text ?? "").Trim();
            _summary.Text = count == 0 ? T("pst.nothingImport")
                : F(Mail.Accounts.Archives.Any(a => a.DisplayName.Equals(name, StringComparison.CurrentCultureIgnoreCase)) ? "pst.importMerge" : "pst.importSummary", N(count), name);
            _go.IsEnabled = count > 0 && name.Length > 0;
        }

        internal async Task Import()
        {
            PstImportOutcome? result = null;
            var name = (_name.Text ?? "").Trim();
            if (!await Work(T("pst.importing"), async (progress, cancel) => result = await Mail.ImportPstAsync(_path, name, _folders.Chosen, progress, cancel),
                    ex =>
                    {
                        if (ex != null) { ShowError(T("pst.importFailed"), ex); return; }
                        SetBody(Text(T("pst.importStopped"), "heading"), Text(T("pst.importStoppedText")), Buttons(ButtonFor(T("common.close"), Close, accent: true)));
                    })) return;
            var r = result!;
            var lines = new List<Control> { Text(T("pst.imported"), "heading"), Text(F("pst.importedText", N(r.Added), r.Archive.DisplayName)) };
            if (r.AlreadyThere > 0) lines.Add(Text(F("pst.importedAlready", N(r.AlreadyThere))));
            if (r.NotMail > 0) lines.Add(Text(F("pst.importedOther", N(r.NotMail))));
            if (r.Failed > 0) lines.Add(Text(F("pst.importedFailed", N(r.Failed))));
            lines.Add(Buttons(ButtonFor(T("common.close"), Close, accent: true)));
            SetBody(lines.ToArray());
        }
    }

    /// <summary>Nome di un archivio locale; ShowDialog&lt;string?&gt; restituisce il nome nuovo o null.</summary>
    public sealed class ArchiveNameWindow : DockStudio.UI.Windows.DockWindow
    {
        public ArchiveNameWindow(string current, IReadOnlyCollection<string> taken) : base(AppInfo.Branding)
        {
            Title = DockPost.Text.T("archive.rename");
            Icon = AppInfo.Icon;
            var name = new TextBox { Text = current };
            var ok = ButtonFor("OK", () => Close(name.Text!.Trim()), accent: true);
            ok.IsDefault = true;
            void Check()
            {
                var n = (name.Text ?? "").Trim();
                ok.IsEnabled = n.Length > 0 && !taken.Contains(n, StringComparer.CurrentCultureIgnoreCase);
            }
            name.TextChanged += (_, _) => Check();
            SetBody(Text(DockPost.Text.T("archive.rename"), "heading"), Text(DockPost.Text.T("pst.archiveName"), "muted"), name,
                Buttons(ButtonFor(DockPost.Text.T("common.cancel"), () => Close(null)), ok));
            Opened += (_, _) => { name.Focus(); name.SelectAll(); };
        }
    }
}

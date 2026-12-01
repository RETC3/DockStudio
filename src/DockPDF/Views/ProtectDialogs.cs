using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Input;
using DockPDF.Engine;
using DockStudio.UI.Windows;

namespace DockPDF.Views
{
    /// <summary>
    /// Oscura il testo cercato e/o le informazioni personali (e-mail, telefoni, codici fiscali, IBAN) in tutte le
    /// pagine: le zone si segnano, si controllano e si applicano al salvataggio.
    /// </summary>
    public sealed class RedactSearchWindow : DockWindow
    {
        private readonly EditorWorkspace _editor;
        private readonly TextBox _find = new();
        private readonly CheckBox _matchCase = new();
        private readonly CheckBox _wholeWords = new();
        private readonly Dictionary<RedactPattern, CheckBox> _patterns = new();
        private readonly TextBlock _result = new() { TextWrapping = Avalonia.Media.TextWrapping.Wrap };

        public RedactSearchWindow(EditorWorkspace editor) : base(AppInfo.Branding)
        {
            _editor = editor;
            Title = Dialogs.L("redact.searchTitle");
            Icon = AppInfo.Icon;
            Width = 480;
            _find.PlaceholderText = Dialogs.L("redact.findPlaceholder");
            _matchCase.Content = Dialogs.L("reader.matchCase");
            _wholeWords.Content = Dialogs.L("reader.wholeWords");
            var patterns = new StackPanel { Spacing = 4 };
            foreach (var p in Enum.GetValues<RedactPattern>())
            {
                var box = new CheckBox { Content = Dialogs.L("redact.pattern." + p.ToString().ToLowerInvariant()) };
                _patterns[p] = box;
                patterns.Children.Add(box);
            }
            _find.KeyDown += async (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; await RunAsync(); } };
            SetBody(
                Text(Dialogs.L("redact.searchTitle"), "heading"),
                Text(Dialogs.L("redact.searchBody"), "muted"),
                _find,
                Dialogs.Row(18, _matchCase, _wholeWords),
                Text(Dialogs.L("redact.patterns"), "heading"),
                patterns,
                _result,
                Buttons(ButtonFor(Dialogs.L("common.close"), () => Close()), ButtonFor(Dialogs.L("redact.mark"), async () => await RunAsync(), accent: true)));
        }

        /// <summary>L'ultimo messaggio (per i controlli automatici).</summary>
        internal string Result => _result.Text ?? "";

        internal void Set(string? text = null, params RedactPattern[] patterns)
        {
            if (text != null) _find.Text = text;
            foreach (var p in patterns) _patterns[p].IsChecked = true;
        }

        internal async System.Threading.Tasks.Task RunAsync()
        {
            var chosen = _patterns.Where(kv => kv.Value.IsChecked == true).Select(kv => kv.Key).ToList();
            int n = await _editor.MarkRedactionsAsync(_find.Text, _matchCase.IsChecked == true, _wholeWords.IsChecked == true, chosen);
            _result.Text = n > 0 ? Dialogs.LF("redact.marked", n) : Dialogs.L("redact.notFound");
        }
    }

    /// <summary>Cosa togliere con "Togli le informazioni nascoste". ShowDialog&lt;SanitizeOptions?&gt;.</summary>
    public sealed class SanitizeWindow : DockWindow
    {
        private readonly CheckBox _metadata = new() { IsChecked = true };
        private readonly CheckBox _attachments = new() { IsChecked = true };
        private readonly CheckBox _scripts = new() { IsChecked = true };
        private readonly CheckBox _thumbnails = new() { IsChecked = true };
        private readonly CheckBox _comments = new() { IsChecked = false };

        public SanitizeWindow() : base(AppInfo.Branding)
        {
            Title = Dialogs.L("sanitize.title");
            Icon = AppInfo.Icon;
            Width = 480;
            _metadata.Content = Dialogs.L("sanitize.metadata");
            _attachments.Content = Dialogs.L("sanitize.attachments");
            _scripts.Content = Dialogs.L("sanitize.scripts");
            _thumbnails.Content = Dialogs.L("sanitize.thumbnails");
            _comments.Content = Dialogs.L("sanitize.comments");
            SetBody(
                Text(Dialogs.L("sanitize.title"), "heading"),
                Text(Dialogs.L("sanitize.body"), "muted"),
                _metadata, _attachments, _scripts, _thumbnails, _comments,
                Text(Dialogs.L("sanitize.note"), "muted"),
                Buttons(ButtonFor(Dialogs.L("common.cancel"), () => Close(null)), ButtonFor(Dialogs.L("sanitize.ok"), () => Close(Options), accent: true)));
        }

        internal SanitizeOptions Options => new()
        {
            Metadata = _metadata.IsChecked == true,
            Attachments = _attachments.IsChecked == true,
            Scripts = _scripts.IsChecked == true,
            Thumbnails = _thumbnails.IsChecked == true,
            Comments = _comments.IsChecked == true,
        };
    }
}

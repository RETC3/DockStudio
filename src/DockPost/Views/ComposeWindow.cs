using System;
using Avalonia.Controls;
using DockPost.Engine;
using DockPost.Mail;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>
    /// Scrittura in una finestra separata (nuovo messaggio da un'altra finestra o "Apri in finestra"): ospita lo
    /// stesso <see cref="InlineComposer"/> del riquadro di lettura. Chiudendo con del testo scritto si chiede conferma.
    /// </summary>
    public sealed class ComposeWindow : Window
    {
        private readonly InlineComposer _composer;
        private bool _closing;

        public ComposeWindow(MailSession mail, Draft draft, InlineComposer? existing = null)
        {
            Classes.Add("dock");
            Icon = AppInfo.Icon;
            Width = 980;
            Height = 760;
            MinWidth = 640;
            MinHeight = 480;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            _composer = existing ?? new InlineComposer(mail, draft, inWindow: true);
            Title = string.IsNullOrWhiteSpace(draft.Subject) ? T("compose.title") : draft.Subject;
            Content = _composer;
            _composer.Closed += sent =>
            {
                if (sent) Sent?.Invoke();
                _closing = true;
                Close();
            };
            Opened += (_, _) => _composer.FocusFirst();
            Closing += async (_, e) =>
            {
                if (_closing || !_composer.HasWork) return;
                e.Cancel = true;
                var confirm = new ConfirmWindow(T("compose.discardTitle"), T("compose.discardBody"), T("compose.discard"));
                if (await confirm.ShowDialog<bool>(this))
                {
                    _closing = true;
                    Close();
                }
            };
        }

        public event Action? Sent;

        internal InlineComposer Composer => _composer;
        internal string BodyText => _composer.Editor.Document.ToPlainText();
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using DockPost.Mail;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>Rete a consumo: la domanda, il segno in basso e la ripresa quando si può scaricare.</summary>
    public sealed partial class MainWindow
    {
        private MeteredWindow? _meteredWindow;
        private bool _meteredAsked;
        private bool _wasHeld;

        private readonly Button _meteredBadge = new()
        {
            Padding = new Thickness(7, 1), CornerRadius = new CornerRadius(3), BorderThickness = new Thickness(0), IsVisible = false,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, FontSize = 11, FontWeight = FontWeight.SemiBold,
        };

        private void FollowMetered()
        {
            _meteredBadge.Click += (_, _) => ShowMetered();
            _wasHeld = _mail.AutomaticHeld;
            if (_mail.Metered is not { } network) return;
            void Changed() => Dispatcher.UIThread.Post(MeteredChanged);
            network.Changed += Changed;
            Closed += (_, _) => network.Changed -= Changed;
        }

        private void UpdateMeteredBadge()
        {
            _meteredBadge.IsVisible = _mail.AutomaticHeld && !_mail.WorkOffline;
            _meteredBadge.Background = new SolidColorBrush(AppInfo.Accent, 0.22);
            _meteredBadge.Content = T("status.meteredBadge");
            ToolTip.SetTip(_meteredBadge, T("status.meteredTip"));
        }

        private void MeteredChanged()
        {
            UpdateMeteredBadge();
            bool held = _mail.AutomaticHeld;
            if (held)
            {
                _status.Text = T("status.metered");
                AskMetered();
            }
            else
            {
                // altra rete, o si è scelto altrove: la domanda non serve più e la prossima volta si rifà
                if (_mail.Metered is not { IsMetered: true }) _meteredAsked = false;
                _meteredWindow?.Close();
                if (_status.Text == T("status.metered")) _status.Text = "";
                if (_wasHeld && !_mail.LocalOnly) SyncNow();
            }
            _wasHeld = held;
        }

        /// <summary>Chiede una volta sola per ogni collegamento a una rete a consumo, se non si è ancora scelto.</summary>
        private void AskMetered()
        {
            if (_meteredAsked || _mail.WorkOffline || _mail.Accounts.Items.Count == 0 || _mail.Metered is not { NeedsAnswer: true }) return;
            ShowMetered();
        }

        private void ShowMetered()
        {
            if (_meteredWindow != null) { _meteredWindow.Activate(); return; }
            _meteredAsked = true;
            var window = _meteredWindow = new MeteredWindow();
            window.Closed += (_, _) =>
            {
                _meteredWindow = null;
                if (window.Choice != MeteredChoice.Ask) App.Metered = window.Choice;
            };
            if (IsVisible && WindowState != WindowState.Minimized) { window.Show(this); return; }
            // DockPost è solo nell'area di notifica: la domanda si vede lo stesso, senza togliere la tastiera a chi sta scrivendo
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            window.ShowActivated = false;
            window.Topmost = true;
            window.Show();
        }

        internal MeteredWindow? MeteredWindowForChecks => _meteredWindow;
        internal bool MeteredBadgeForChecks => _meteredBadge.IsVisible;
    }
}

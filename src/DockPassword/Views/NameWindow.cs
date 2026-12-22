using System;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using DockStudio.UI.Windows;

namespace DockPassword.Views
{
    /// <summary>Chiede un nome (per esempio di un profilo); ShowDialog&lt;string?&gt; restituisce il nome, o null se si annulla.</summary>
    public sealed class NameWindow : DockWindow
    {
        private readonly TextBox _name;
        private readonly TextBlock _problem;
        private readonly Func<string, string?> _check;

        /// <param name="check">Il testo dell'errore per un nome che non va, null se va bene.</param>
        public NameWindow(string title, string message, string confirm, string initial, Func<string, string?> check) : base(AppInfo.Branding)
        {
            _check = check;
            Title = title;
            Icon = AppInfo.Icon;
            Topmost = true; // come la tabella, altrimenti ci finirebbe sotto
            _name = new TextBox { Text = initial, MinHeight = 38, VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 60 };
            Avalonia.Automation.AutomationProperties.SetName(_name, DockPassword.Text.T("profile.name"));
            _problem = Text("", "muted");
            _problem.IsVisible = false;
            _name.TextChanged += (_, _) => _problem.IsVisible = false;
            _name.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                Confirm();
            };
            SetBody(Text(title, "heading"), Text(message), _name, _problem, Buttons(
                ButtonFor(DockPassword.Text.T("common.cancel"), () => Close(null)),
                ButtonFor(confirm, Confirm, accent: true)));
            Opened += (_, _) =>
            {
                _name.Focus();
                _name.SelectAll();
            };
        }

        private void Confirm()
        {
            var name = (_name.Text ?? "").Trim();
            if (_check(name) is { } problem)
            {
                _problem.Text = problem;
                _problem.IsVisible = true;
                return;
            }
            Close(name);
        }
    }
}

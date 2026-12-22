using DockStudio.UI.Windows;

namespace DockPassword.Views
{
    /// <summary>Domanda di conferma con due pulsanti; ShowDialog&lt;bool&gt; restituisce true se si conferma.</summary>
    public sealed class ConfirmWindow : DockWindow
    {
        public ConfirmWindow(string title, string message, string confirm) : base(AppInfo.Branding)
        {
            Title = title;
            Icon = AppInfo.Icon;
            Topmost = true; // come la tabella, altrimenti ci finirebbe sotto
            SetBody(Text(title, "heading"), Text(message), Buttons(
                ButtonFor(DockPassword.Text.T("common.cancel"), () => Close(false)),
                ButtonFor(confirm, () => Close(true), accent: true)));
        }
    }
}

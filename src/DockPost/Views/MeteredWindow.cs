using Avalonia.Controls;
using Avalonia.Input;
using DockPost.Mail;

namespace DockPost.Views
{
    /// <summary>
    /// La connessione è a consumo: scaricare la posta lo stesso? Restituisce <see cref="MeteredChoice.Ask"/> se si
    /// chiude senza scegliere.
    /// </summary>
    public sealed class MeteredWindow : OrganizeWindow
    {
        public MeteredWindow() : base(DockPost.Text.T("metered.title"))
        {
            Width = 480;
            Hold = ButtonFor(P("metered.hold"), () => Answer(MeteredChoice.Hold));
            Download = ButtonFor(P("metered.download"), () => Answer(MeteredChoice.Download), accent: true);
            SetBody(Text(Title!, "heading"), Text(P("metered.body")), Text(P("metered.remember"), "muted"), Buttons(Hold, Download));
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(); };
        }

        public MeteredChoice Choice { get; private set; } = MeteredChoice.Ask;
        internal Button Hold { get; }
        internal Button Download { get; }

        private void Answer(MeteredChoice choice)
        {
            Choice = choice;
            Close();
        }
    }
}

using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using DockStudio.UI;

namespace DockPost.Views
{
    /// <summary>
    /// Il simbolo di DockPost in vettoriale (riquadro 128 × 128): quadrato nel colore principale, una busta aperta da cui spunta la
    /// mascotte di DockStudio (seduta nella busta, senza piedi) e il punto giallo di posta nuova. Stesso disegno di site/public/apps/dockpost/logo.svg; l'icona
    /// dell'exe (Assets/app.ico) si rigenera da qui con i controlli (LogoChecks, immagine dockpost-app.ico).
    /// </summary>
    public sealed class LogoMark : Control
    {
        /// <summary>Giallo del punto di posta nuova.</summary>
        public static readonly Color Notice = Color.Parse("#FFC94D");

        /// <summary>Turchese del logo: l'icona dell'exe e del sito usano sempre questo, la finestra il colore principale scelto.</summary>
        public static readonly Color Teal = Color.Parse("#0897A8");

        private static readonly Geometry Pocket = Geometry.Parse("M18 62 L64 82 L110 62 V103 A7 7 0 0 1 103 110 H25 A7 7 0 0 1 18 103 Z");

        public LogoMark()
        {
            Width = 28;
            Height = 28;
        }

        /// <summary>Colore del fondo; null = il colore principale dell'app.</summary>
        public Color? Background { get; set; }

        public override void Render(DrawingContext context) =>
            Draw(context, System.Math.Min(Bounds.Width, Bounds.Height), Background ?? AppInfo.Accent);

        /// <summary>Disegna il logo grande <paramref name="size"/> nell'angolo in alto a sinistra.</summary>
        public static void Draw(DrawingContext context, double size, Color background)
        {
            using var scale = context.PushTransform(Matrix.CreateScale(size / 128, size / 128));
            context.DrawRectangle(new SolidColorBrush(background), null, new Rect(4, 4, 120, 120), 28, 28);
            // il retro della busta, poi la mascotte, poi la tasca davanti che la copre fino alla pancia
            context.DrawRectangle(new SolidColorBrush(Color.Parse("#CDEFF3")), null, new Rect(18, 50, 92, 60), 7, 7);
            DockMascot.DrawStill(context, new Rect(30, 20, 66, 66), feet: false);
            context.DrawGeometry(Brushes.White, null, Pocket);
            context.DrawEllipse(new SolidColorBrush(Notice), null, new Point(104, 30), 9, 9);
        }
    }
}

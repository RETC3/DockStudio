using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace DockPost.Views
{
    /// <summary>
    /// Il simbolo di DockPost in vettoriale: quadrato turchese con una busta bianca e un punto giallo di posta nuova. Stesso disegno di
    /// site/public/apps/dockpost/logo.svg e dell'icona dell'exe (scripts/make-dockpost-icon.ps1).
    /// </summary>
    public sealed class LogoMark : Control
    {
        /// <summary>Giallo del punto di posta nuova.</summary>
        public static readonly Color Notice = Color.Parse("#FFC94D");

        public LogoMark()
        {
            Width = 28;
            Height = 28;
        }

        public override void Render(DrawingContext context)
        {
            double s = System.Math.Min(Bounds.Width, Bounds.Height) / 32.0;
            var accent = new SolidColorBrush(AppInfo.Accent);
            context.DrawRectangle(accent, null, new Rect(1 * s, 1 * s, 30 * s, 30 * s), 7 * s, 7 * s);
            context.DrawRectangle(Brushes.White, null, new Rect(5 * s, 10 * s, 20 * s, 14 * s), 2 * s, 2 * s);
            var flap = new StreamGeometry();
            using (var g = flap.Open())
            {
                g.BeginFigure(new Point(6.5 * s, 11.5 * s), false);
                g.LineTo(new Point(15 * s, 18 * s));
                g.LineTo(new Point(23.5 * s, 11.5 * s));
                g.EndFigure(false);
            }
            context.DrawGeometry(null, new Pen(accent, 1.8 * s, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), flap);
            // avviso di posta nuova, staccato dalla busta da un bordo del colore di fondo
            context.DrawEllipse(new SolidColorBrush(Notice), new Pen(accent, 1.6 * s), new Point(24.5 * s, 9.5 * s), 4.3 * s, 4.3 * s);
        }
    }
}

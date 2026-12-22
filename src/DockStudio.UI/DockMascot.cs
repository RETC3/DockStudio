using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace DockStudio.UI
{
    /// <summary>
    /// La mascotte di DockStudio: la "D" a moduli del logo con occhi, piedi e una chiave in mano.
    /// Sbatte gli occhi ogni tanto e alza la chiave quando <see cref="IsOpen"/> è vero.
    /// Stesso disegno di site/public/mascotte.svg (riquadro 120 × 120).
    /// </summary>
    public sealed class DockMascot : Control
    {
        public static readonly StyledProperty<bool> IsOpenProperty = AvaloniaProperty.Register<DockMascot, bool>(nameof(IsOpen));

        private static readonly IBrush Body = new SolidColorBrush(DockTheme.SuiteBlue);
        private static readonly IBrush Ink = new SolidColorBrush(Color.Parse("#111216"));
        private static readonly IBrush Paper = new SolidColorBrush(Color.Parse("#FBFAF7"));
        private static readonly IBrush Gold = new SolidColorBrush(Color.Parse("#FFC94D"));

        private static readonly Geometry Modules = Geometry.Parse(
            "M26 18h8a4 4 0 0 1 4 4v58a4 4 0 0 1-4 4h-8a4 4 0 0 1-4-4v-58a4 4 0 0 1 4-4z " +
            "M43 18h17a30 30 0 0 1 29 23h-46z " +
            "M46 46h42a3 3 0 0 1 3 3v5a3 3 0 0 1-3 3h-42a3 3 0 0 1-3-3v-5a3 3 0 0 1 3-3z " +
            "M43 62h46a30 30 0 0 1-29 22h-17z");
        private static readonly Geometry Feet = Geometry.Parse("M32 88v11h9 M66 88v11h9");
        private static readonly Geometry Key = Geometry.Parse("M99 58a7 7 0 1 1 0.1 0 M99 58v24 M99 74h7 M99 81h7");

        // Il contorno chiaro, come un adesivo, la rende leggibile su qualsiasi sfondo del desktop.
        private static readonly Pen Sticker = new(Paper, 7, lineJoin: PenLineJoin.Round);
        private static readonly Pen FeetSticker = new(Paper, 13, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        private static readonly Pen KeySticker = new(Paper, 11, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        private static readonly Pen FeetPen = new(Ink, 6, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);
        private static readonly Pen KeyPen = new(Gold, 5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round);

        private const double KeyLift = 9;
        private readonly DispatcherTimer _frames = new() { Interval = TimeSpan.FromMilliseconds(16) };
        private readonly DispatcherTimer _blinks = new() { Interval = TimeSpan.FromSeconds(4.5) };
        private double _lift;
        private double _blink = 1; // 0 → 1 durante il battito; 1 = occhi aperti

        static DockMascot() => AffectsRender<DockMascot>(IsOpenProperty);

        public DockMascot()
        {
            Width = 104;
            Height = 104;
            _frames.Tick += (_, _) => Step();
            _blinks.Tick += (_, _) => { _blink = 0; _frames.Start(); };
        }

        /// <summary>Vero mentre la finestra dell'app è aperta: la chiave sale.</summary>
        public bool IsOpen
        {
            get => GetValue(IsOpenProperty);
            set => SetValue(IsOpenProperty, value);
        }

        /// <summary>Falso se l'utente ha spento le animazioni di Windows: la mascotte resta ferma.</summary>
        public bool Animated { get; set; } = true;

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property != IsOpenProperty) return;
            if (Animated) _frames.Start();
            else _lift = IsOpen ? KeyLift : 0;
        }

        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            if (Animated) _blinks.Start();
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnDetachedFromVisualTree(e);
            _blinks.Stop();
            _frames.Stop();
        }

        private void Step()
        {
            double target = IsOpen ? KeyLift : 0;
            _lift += (target - _lift) * 0.25;
            if (Math.Abs(target - _lift) < 0.1) _lift = target;
            _blink = Math.Min(1, _blink + 0.1);
            if (_lift == target && _blink >= 1) _frames.Stop();
            InvalidateVisual();
        }

        /// <summary>
        /// La mascotte ferma, senza chiave né contorno, dentro <paramref name="area"/> (riquadro 120 × 120):
        /// per i loghi delle app (per esempio quello di DockPost, che la mette nella busta).
        /// </summary>
        public static void DrawStill(DrawingContext context, Rect area, bool feet = true)
        {
            double s = Math.Min(area.Width, area.Height) / 120;
            using var place = context.PushTransform(Matrix.CreateScale(s, s) * Matrix.CreateTranslation(area.X, area.Y));
            context.DrawGeometry(Body, null, Modules);
            if (feet) context.DrawGeometry(null, FeetPen, Feet);
            foreach (var x in new[] { 54.0, 71.0 })
            {
                context.DrawEllipse(Brushes.White, null, new Point(x, 31), 6.5, 6.5);
                context.DrawEllipse(Ink, null, new Point(x + 2, 32), 3.2, 3.2);
            }
        }

        public override void Render(DrawingContext context)
        {
            double s = Math.Min(Bounds.Width, Bounds.Height) / 120;
            // Tutta l'area si può cliccare, anche tra un modulo e l'altro.
            context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));
            using var scale = context.PushTransform(Matrix.CreateScale(s, s));
            var lift = Matrix.CreateTranslation(0, -_lift);

            context.DrawGeometry(null, FeetSticker, Feet);
            context.DrawGeometry(Paper, Sticker, Modules);
            using (context.PushTransform(lift)) context.DrawGeometry(null, KeySticker, Key);

            context.DrawGeometry(Body, null, Modules);
            context.DrawGeometry(null, FeetPen, Feet);
            using (context.PushTransform(lift)) context.DrawGeometry(null, KeyPen, Key);

            double open = Math.Max(0.1, Math.Abs(_blink * 2 - 1));
            foreach (var x in new[] { 54.0, 71.0 })
            {
                context.DrawEllipse(Brushes.White, null, new Point(x, 31), 6.5, 6.5 * open);
                context.DrawEllipse(Ink, null, new Point(x + 2, 32), 3.2, 3.2 * open);
            }
        }
    }
}

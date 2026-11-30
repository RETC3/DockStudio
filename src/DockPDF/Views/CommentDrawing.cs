using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Media;
using DockPDF.Engine;

namespace DockPDF.Views
{
    /// <summary>
    /// Disegno dei commenti con Avalonia, uguale a quello che <see cref="PdfComments"/> scrive nel PDF: serve per i
    /// commenti nuovi o cambiati, finché non si salva.
    /// </summary>
    internal static class CommentDrawing
    {
        private static Rect R(PageRect r, double z) => new(r.X * z, r.Y * z, r.Width * z, r.Height * z);

        private static Point P(PagePoint p, double z) => new(p.X * z, p.Y * z);

        private static IBrush B(Argb c) => EditDrawing.Brush(c);

        private static Argb Opaque(Argb c) => c with { Value = c.Value | 0xFF000000 };

        public static void Draw(DrawingContext dc, PdfComment c, double z)
        {
            using var _ = c.Color.A < 255 && c.Kind != CommentKind.Highlight ? dc.PushOpacity(c.Color.A / 255.0) : default(DrawingContext.PushedState?);
            var color = c.Kind == CommentKind.Highlight ? c.Color : Opaque(c.Color);
            switch (c.Kind)
            {
                case CommentKind.Note:
                {
                    double s = c.Box.Width / 20 * z, x = c.Box.X * z, y = c.Box.Y * z;
                    Point Q(double px, double py) => new(x + px * s, y + py * s);
                    var g = new StreamGeometry();
                    using (var ctx = g.Open())
                    {
                        ctx.BeginFigure(Q(2, 2), true);
                        foreach (var p in new[] { Q(18, 2), Q(18, 14), Q(10, 14), Q(5, 18.5), Q(6, 14), Q(2, 14) }) ctx.LineTo(p);
                        ctx.EndFigure(true);
                    }
                    var dark = new Pen(new SolidColorBrush(Color.FromRgb(64, 64, 64)), Math.Max(0.6, 0.8 * s), lineJoin: PenLineJoin.Round);
                    dc.DrawGeometry(B(color), dark, g);
                    dc.DrawLine(dark, Q(5, 5.5), Q(15, 5.5));
                    dc.DrawLine(dark, Q(5, 8), Q(15, 8));
                    dc.DrawLine(dark, Q(5, 10.5), Q(12, 10.5));
                    break;
                }
                case CommentKind.FreeText:
                {
                    var ft = EditDrawing.Text(c.Text, FontFamilyKind.Sans, c.FontSize, color, false, false, z, c.Box.Width - 4);
                    dc.DrawText(ft, new Point((c.Box.X + 2) * z, (c.Box.Y + 2) * z));
                    break;
                }
                case CommentKind.Highlight:
                    foreach (var q in c.Quads) dc.DrawRectangle(B(color), null, R(q, z));
                    break;
                case CommentKind.Underline or CommentKind.StrikeOut:
                    foreach (var q in c.Quads)
                    {
                        double w = Math.Max(0.6, q.Height / 14);
                        double y = c.Kind == CommentKind.Underline ? q.Bottom - w : q.Y + q.Height * 0.55;
                        dc.DrawLine(new Pen(B(color), w * z), new Point(q.X * z, y * z), new Point(q.Right * z, y * z));
                    }
                    break;
                case CommentKind.Squiggly:
                    foreach (var q in c.Quads)
                    {
                        double w = Math.Max(0.6, q.Height / 16), step = Math.Max(2, q.Height / 6), amp = step / 2;
                        double y = q.Bottom - amp;
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(new Point(q.X * z, y * z), false);
                            int k = 1;
                            for (double x = q.X + step; x <= q.Right + 0.01; x += step, k++)
                                ctx.LineTo(new Point(x * z, (y + (k % 2 == 1 ? amp : 0)) * z));
                            ctx.EndFigure(false);
                        }
                        dc.DrawGeometry(null, new Pen(B(color), w * z, lineJoin: PenLineJoin.Round), g);
                    }
                    break;
                case CommentKind.Ink:
                    EditDrawing.DrawStrokes(dc, c.Ink.Select(s => (IReadOnlyList<Point>)s.Select(p => P(p, z)).ToList()), B(color), c.Width * z);
                    break;
                case CommentKind.Line or CommentKind.Arrow:
                {
                    dc.DrawLine(new Pen(B(color), c.Width * z, lineCap: PenLineCap.Round), P(c.From, z), P(c.To, z));
                    if (c.Kind == CommentKind.Arrow && PdfComments.ArrowHead(c.From, c.To, c.Width) is { } head)
                    {
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(P(c.To, z), true);
                            ctx.LineTo(P(head.A, z));
                            ctx.LineTo(P(head.B, z));
                            ctx.EndFigure(true);
                        }
                        dc.DrawGeometry(B(color), null, g);
                    }
                    break;
                }
                case CommentKind.Square:
                    dc.DrawRectangle(null, new Pen(B(color), c.Width * z, lineJoin: PenLineJoin.Round), R(c.Box, z).Deflate(c.Width * z / 2));
                    break;
                case CommentKind.Circle:
                {
                    var r = R(c.Box, z).Deflate(c.Width * z / 2);
                    dc.DrawEllipse(null, new Pen(B(color), c.Width * z), r.Center, r.Width / 2, r.Height / 2);
                    break;
                }
                case CommentKind.Stamp:
                {
                    var box = new PageRect(c.Box.X + 1.5, c.Box.Y + 1.5, c.Box.Width - 3, c.Box.Height - 3);
                    double radius = Math.Min(6, box.Height / 4) * z;
                    dc.DrawRectangle(null, new Pen(B(color), 2.5 * z), R(box, z), radius, radius);
                    var label = c.StampLabel.ToUpperInvariant();
                    double size = PdfComments.StampFontSize(label, box);
                    var ft = new FormattedText(label.Length == 0 ? " " : label, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                        EditDrawing.Typeface(FontFamilyKind.Sans, true, false), Math.Max(1, size * z), B(color));
                    var r = R(box, z);
                    dc.DrawText(ft, new Point(r.X + (r.Width - ft.Width) / 2, r.Y + (r.Height - ft.Height) / 2));
                    break;
                }
            }
        }

        /// <summary>Il riquadro occupato dal commento (per selezionarlo), in punti.</summary>
        public static PageRect Bounds(PdfComment c) => c.Kind switch
        {
            CommentKind.Ink => PdfComment.BoundsOf(c.Ink.SelectMany(s => s), Math.Max(3, c.Width)),
            CommentKind.Line or CommentKind.Arrow => PdfComment.BoundsOf(new[] { c.From, c.To }, Math.Max(4, c.Width * 2)),
            _ when c.IsTextMarkup && c.Quads.Count > 0 => PdfComment.Union(c.Quads),
            _ => c.Box,
        };

        /// <summary>True se il punto (in punti) tocca il commento.</summary>
        public static bool Hit(PdfComment c, PagePoint p, double tolerance)
        {
            switch (c.Kind)
            {
                case CommentKind.Line or CommentKind.Arrow:
                    return Distance(p, c.From, c.To) <= Math.Max(tolerance, c.Width);
                case CommentKind.Ink:
                    foreach (var s in c.Ink)
                        for (int i = 0; i < s.Count; i++)
                            if (Distance(p, s[i], s[Math.Min(i + 1, s.Count - 1)]) <= Math.Max(tolerance, c.Width)) return true;
                    return false;
                case CommentKind.Highlight or CommentKind.Underline or CommentKind.StrikeOut or CommentKind.Squiggly:
                    return c.Quads.Any(q => q.Contains(p.X, p.Y));
                default:
                    var b = c.Box;
                    return new PageRect(b.X - tolerance, b.Y - tolerance, b.Width + 2 * tolerance, b.Height + 2 * tolerance).Contains(p.X, p.Y);
            }
        }

        private static double Distance(PagePoint p, PagePoint a, PagePoint b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y;
            double len = dx * dx + dy * dy;
            double t = len < 1e-9 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
            double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
            return Math.Sqrt(x * x + y * y);
        }
    }
}

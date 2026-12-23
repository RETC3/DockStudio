using System;
using Avalonia.Media;

namespace DockPost.Views
{
    /// <summary>I colori scritti nei messaggi, adattati al tema: con quello scuro gli sfondi chiari si scuriscono e il testo resta leggibile.</summary>
    internal static class MailColors
    {
        private static readonly Color DarkPage = Color.Parse("#24262B");

        internal static Color Page(bool dark) => dark ? DarkPage : Colors.White;

        private static Color From(int rgb) => Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);

        private static double Luminance(Color c)
        {
            static double Part(byte v) { double x = v / 255.0; return x <= 0.03928 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4); }
            return 0.2126 * Part(c.R) + 0.7152 * Part(c.G) + 0.0722 * Part(c.B);
        }

        internal static double Contrast(Color a, Color b)
        {
            double x = Luminance(a), y = Luminance(b);
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }

        private static Color WithLightness(Color c, double lightness)
        {
            var hsl = c.ToHsl();
            return new HslColor(1, hsl.H, hsl.S, Math.Clamp(lightness, 0, 1)).ToRgb();
        }

        internal static Color Background(int rgb, bool dark)
        {
            var c = From(rgb);
            if (!dark || Luminance(c) < 0.4) return c;
            double l = c.ToHsl().L;
            return l > 0.985 ? DarkPage : WithLightness(c, 0.2 + (1 - l) * 0.5);
        }

        /// <summary>Colore del testo sul suo sfondo: quello del messaggio, se si legge.</summary>
        internal static Color Text(int rgb, Color back)
        {
            var c = From(rgb);
            // sullo sfondo scuro il testo sottile si legge peggio: si chiede di più
            double enough = Luminance(back) < 0.18 ? 4 : 2;
            if (Contrast(c, back) >= enough) return c;
            var flipped = WithLightness(c, 1 - c.ToHsl().L);
            return Contrast(flipped, back) >= enough ? flipped : Readable(back);
        }

        /// <summary>Nero o bianco, quello che si legge meglio.</summary>
        internal static Color Readable(Color back)
        {
            var ink = Color.Parse("#1D1F24");
            var white = Color.Parse("#ECEDEF");
            return Contrast(ink, back) >= Contrast(white, back) ? ink : white;
        }
    }
}

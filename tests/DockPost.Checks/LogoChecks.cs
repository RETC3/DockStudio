using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using DockPost.Views;

namespace DockPost.Checks
{
    /// <summary>
    /// Il logo di DockPost disegnato da <see cref="LogoMark"/> a tutte le misure dell'icona: scrive l'anteprima
    /// (logo-misure.png) e l'icona dell'exe (dockpost-app.ico), da copiare in src/DockPost/Assets/app.ico quando cambia il logo.
    /// </summary>
    internal static class LogoChecks
    {
        private static readonly int[] Sizes = { 16, 20, 24, 32, 40, 48, 64, 128, 256 };

        public static void Run(Action<bool, string> check, string images)
        {
            var pngs = new List<byte[]>();
            foreach (var size in Sizes)
            {
                using var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
                using (var context = bitmap.CreateDrawingContext()) LogoMark.Draw(context, size, LogoMark.Teal);
                using var png = new MemoryStream();
                bitmap.Save(png, PngBitmapEncoderOptions.Default);
                pngs.Add(png.ToArray());
            }
            check(pngs.TrueForAll(p => p.Length > 60), "logo: disegnato a tutte le misure dell'icona");

            var ico = Path.Combine(images, "dockpost-app.ico");
            using (var file = File.Create(ico))
            using (var w = new BinaryWriter(file))
            {
                w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)Sizes.Length);
                int offset = 6 + 16 * Sizes.Length;
                for (int i = 0; i < Sizes.Length; i++)
                {
                    byte dim = (byte)(Sizes[i] >= 256 ? 0 : Sizes[i]);
                    w.Write(dim); w.Write(dim); w.Write((byte)0); w.Write((byte)0);
                    w.Write((ushort)1); w.Write((ushort)32);
                    w.Write((uint)pngs[i].Length); w.Write((uint)offset);
                    offset += pngs[i].Length;
                }
                foreach (var p in pngs) w.Write(p);
            }
            check(new FileInfo(ico).Length > 1000, $"logo: icona dell'exe scritta ({Path.GetFileName(ico)})");

            // anteprima: tutte le misure su fondo chiaro e scuro, poi le piccole ingrandite per vedere i pixel
            using var sheet = new RenderTargetBitmap(new PixelSize(900, 420), new Vector(96, 96));
            using (var context = sheet.CreateDrawingContext())
            {
                context.DrawRectangle(new SolidColorBrush(Color.Parse("#F6F7F9")), null, new Rect(0, 0, 900, 140));
                context.DrawRectangle(new SolidColorBrush(Color.Parse("#1B1C20")), null, new Rect(0, 140, 900, 140));
                context.DrawRectangle(new SolidColorBrush(Color.Parse("#F6F7F9")), null, new Rect(0, 280, 900, 140));
                for (int row = 0; row < 2; row++)
                {
                    double x = 12;
                    foreach (var p in pngs)
                    {
                        using var img = new Bitmap(new MemoryStream(p));
                        double dim = Math.Min(img.PixelSize.Width, 128);
                        context.DrawImage(img, new Rect(x, 70 - dim / 2 + 140 * row, dim, dim));
                        x += dim + 14;
                    }
                }
                double zx = 12;
                for (int i = 0; i < 4; i++)
                {
                    using var img = new Bitmap(new MemoryStream(pngs[i]));
                    using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
                        context.DrawImage(img, new Rect(zx, 290, 120, 120));
                    zx += 134;
                }
            }
            sheet.Save(Path.Combine(images, "logo-misure.png"), PngBitmapEncoderOptions.Default);

            // il numero dei messaggi da leggere sull'icona nell'area di notifica e sulla barra delle applicazioni
            check(UnreadBadge.Label(7) == "7" && UnreadBadge.Label(42) == "42" && UnreadBadge.Label(150) == "99+", "numero da leggere: 7, 42, oltre 99 «99+»");
            var plain = UnreadBadge.TrayPng(0);
            var seven = UnreadBadge.TrayPng(7);
            check(!plain.AsSpan().SequenceEqual(seven) && UnreadBadge.OverlayPng(15).Length > 100, "icona con il numero diversa da quella senza; numero per la barra delle applicazioni");
            using var badges = new RenderTargetBitmap(new PixelSize(560, 120), new Vector(96, 96));
            using (var context = badges.CreateDrawingContext())
            {
                context.DrawRectangle(new SolidColorBrush(Color.Parse("#F6F7F9")), null, new Rect(0, 0, 280, 120));
                context.DrawRectangle(new SolidColorBrush(Color.Parse("#1B1C20")), null, new Rect(280, 0, 280, 120));
                double x = 10;
                foreach (var (n, size) in new[] { (1, 16), (7, 24), (23, 32), (150, 64), (1, 16), (7, 24), (23, 32), (150, 64) })
                {
                    using var img = new Bitmap(new MemoryStream(UnreadBadge.TrayPng(n, size)));
                    context.DrawImage(img, new Rect(x, 60 - size / 2.0, size, size));
                    x += size + 22;
                }
                using var overlay = new Bitmap(new MemoryStream(UnreadBadge.OverlayPng(23)));
                context.DrawImage(overlay, new Rect(250, 8, 16, 16));
            }
            badges.Save(Path.Combine(images, "numero-da-leggere.png"), PngBitmapEncoderOptions.Default);
        }
    }
}

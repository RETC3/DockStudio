using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using DockPost.Editor;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>Pezzi delle barre di formattazione, comuni alla scrittura dei messaggi e alle firme.</summary>
    internal static class EditorTools
    {
        public static readonly string[] Fonts = { "Segoe UI", "Arial", "Calibri", "Cambria", "Georgia", "Times New Roman", "Verdana", "Tahoma", "Consolas", "Courier New" };
        public static readonly double[] Sizes = { 8, 9, 10, 11, 12, 14, 16, 18, 20, 24, 28, 36 };
        public static readonly string[] Palette = { "#000000", "#404040", "#7F7F7F", "#C00000", "#E8590C", "#F0A30A", "#2B8A3E", "#1A5FB4", "#6741D9", "#C2255C" };
        public static readonly string[] HighlightPalette = { "#FFF3A3", "#C3FAE8", "#D0EBFF", "#FFDEEB", "#FFE8CC" };

        public static ToggleButton Toggle(ToggleButton b, string glyph, string tip, Action click)
        {
            b.Content = Icons.Glyph(glyph, 14);
            b.Padding = new Thickness(7, 5);
            b.Background = Brushes.Transparent;
            b.BorderThickness = new Thickness(0);
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => click();
            return b;
        }

        public static Button Flat(string glyph, string? text, string? tip, Action? click = null, bool dropDown = false)
        {
            var b = new Button { Content = Icons.Label(glyph, text, dropDown), Padding = new Thickness(7, 5), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
            if (tip != null) ToolTip.SetTip(b, tip);
            if (click != null) b.Click += (_, _) => click();
            return b;
        }

        public static Border Separator() => new() { Width = 1, Margin = new Thickness(4, 4), Background = new SolidColorBrush(Colors.Gray, 0.35) };

        public static MenuFlyout ColorFlyout(RichTextEditor editor, string[] colors, Action<Color?> apply)
        {
            var flyout = new MenuFlyout();
            var panel = new WrapPanel { Width = 170 };
            foreach (var hex in colors)
            {
                var swatch = new Button { Width = 26, Height = 26, Margin = new Thickness(3), Padding = new Thickness(0), Background = new SolidColorBrush(Color.Parse(hex)), CornerRadius = new CornerRadius(4) };
                swatch.Click += (_, _) => { apply(Color.Parse(hex)); flyout.Hide(); editor.Focus(); };
                panel.Children.Add(swatch);
            }
            var auto = new Button { Content = T("format.automatic"), Margin = new Thickness(3), Padding = new Thickness(8, 3) };
            auto.Click += (_, _) => { apply(null); flyout.Hide(); editor.Focus(); };
            panel.Children.Add(auto);
            flyout.Items.Add(new MenuItem { Header = panel, Padding = new Thickness(0) });
            return flyout;
        }

        /// <summary>Fa scegliere delle immagini; quelle oltre <paramref name="maxBytes"/> si saltano e si avvisa.</summary>
        public static async Task<List<(byte[] Data, string Name, string Type)>> PickPictures(IStorageProvider storage, long maxBytes, Action tooBig)
        {
            var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = T("compose.pictures"),
                FileTypeFilter = new[] { new FilePickerFileType(T("compose.pictures")) { Patterns = new[] { "*.png", "*.jpg", "*.jpeg", "*.gif", "*.bmp", "*.webp" } } },
            });
            var pictures = new List<(byte[], string, string)>();
            foreach (var path in files.Select(f => f.TryGetLocalPath()).OfType<string>())
            {
                if (new FileInfo(path).Length > maxBytes) { tooBig(); continue; }
                var ext = Path.GetExtension(path).ToLowerInvariant().TrimStart('.');
                pictures.Add((await File.ReadAllBytesAsync(path), Path.GetFileName(path),
                    ext switch { "jpg" or "jpeg" => "image/jpeg", "gif" => "image/gif", "bmp" => "image/bmp", "webp" => "image/webp", _ => "image/png" }));
            }
            return pictures;
        }
    }
}

using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace DockPost.Views
{
    /// <summary>
    /// Il numero dei messaggi da leggere sulle icone, come in Outlook: un cerchio rosso con il numero sull'icona
    /// nell'area di notifica (anche a finestra chiusa) e sul pulsante della barra delle applicazioni.
    /// </summary>
    internal static class UnreadBadge
    {
        private static readonly Color Red = Color.Parse("#D13438");

        /// <summary>"1" … "99", oltre "99+".</summary>
        internal static string Label(int unread) => unread > 99 ? "99+" : unread.ToString(CultureInfo.InvariantCulture);

        /// <summary>Il cerchio rosso con il numero, grande <paramref name="d"/>, centrato in <paramref name="center"/>.</summary>
        private static void DrawCount(DrawingContext context, Point center, double d, int unread)
        {
            var label = Label(unread);
            var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI", FontStyle.Normal, FontWeight.Bold), d * (label.Length > 2 ? 0.46 : label.Length > 1 ? 0.6 : 0.72), Brushes.White);
            double w = Math.Max(d, text.Width + d * 0.36);
            var box = new Rect(center.X - w / 2, center.Y - d / 2, w, d);
            context.DrawRectangle(new SolidColorBrush(Red), new Pen(Brushes.White, Math.Max(1, d * 0.08)), box, d / 2, d / 2);
            context.DrawText(text, new Point(center.X - text.Width / 2, center.Y - text.Height / 2));
        }

        private static byte[] Png(int size, Action<DrawingContext> draw)
        {
            using var bitmap = new RenderTargetBitmap(new PixelSize(size, size), new Vector(96, 96));
            using (var context = bitmap.CreateDrawingContext()) draw(context);
            using var png = new MemoryStream();
            bitmap.Save(png, PngBitmapEncoderOptions.Default);
            return png.ToArray();
        }

        /// <summary>Il logo di DockPost con il numero in basso a destra (icona nell'area di notifica).</summary>
        internal static byte[] TrayPng(int unread, int size = 32) => Png(size, c =>
        {
            LogoMark.Draw(c, size, LogoMark.Teal);
            if (unread > 0) DrawCount(c, new Point(size * 0.70, size * 0.70), size * 0.58, unread);
        });

        /// <summary>Solo il cerchio con il numero: l'"overlay" che Windows mette sul pulsante della barra delle applicazioni.</summary>
        internal static byte[] OverlayPng(int unread, int size = 32) => Png(size, c => DrawCount(c, new Point(size / 2.0, size / 2.0), size * 0.94, unread));

        internal static WindowIcon TrayIcon(int unread) => new(new MemoryStream(TrayPng(unread)));

        // ---- Barra delle applicazioni (Windows) -------------------------------------------------------------

        private static ITaskbarList3? _taskbar;
        private static IntPtr _overlay;

        /// <summary>Numero sul pulsante della finestra nella barra delle applicazioni; 0 lo toglie.</summary>
        internal static void SetTaskbar(Window window, int unread, string description)
        {
            if (!OperatingSystem.IsWindows()) return;
            try
            {
                if (window.TryGetPlatformHandle()?.Handle is not { } hwnd || hwnd == IntPtr.Zero) return;
                if (_taskbar == null)
                {
                    _taskbar = (ITaskbarList3)new TaskbarList();
                    _taskbar.HrInit();
                }
                var icon = IntPtr.Zero;
                if (unread > 0)
                {
                    var png = OverlayPng(unread);
                    icon = CreateIconFromResourceEx(png, (uint)png.Length, true, 0x00030000, 32, 32, 0);
                }
                _taskbar.SetOverlayIcon(hwnd, icon, unread > 0 ? description : "");
                if (_overlay != IntPtr.Zero) DestroyIcon(_overlay);
                _overlay = icon;
            }
            catch (Exception) { /* barra delle applicazioni non disponibile (Explorer riavviato, sessione remota): niente numero */ }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr CreateIconFromResourceEx(byte[] data, uint size, bool icon, uint version, int cx, int cy, uint flags);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyIcon(IntPtr icon);

        [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090"), ClassInterface(ClassInterfaceType.None)]
        private class TaskbarList { }

        [ComImport, Guid("ea1afb91-9e28-4b86-90e9-9e9f8a5eefaf"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITaskbarList3
        {
            // ITaskbarList
            void HrInit();
            void AddTab(IntPtr hwnd);
            void DeleteTab(IntPtr hwnd);
            void ActivateTab(IntPtr hwnd);
            void SetActiveAlt(IntPtr hwnd);
            // ITaskbarList2
            void MarkFullscreenWindow(IntPtr hwnd, [MarshalAs(UnmanagedType.Bool)] bool fullscreen);
            // ITaskbarList3
            void SetProgressValue(IntPtr hwnd, ulong completed, ulong total);
            void SetProgressState(IntPtr hwnd, int flags);
            void RegisterTab(IntPtr tab, IntPtr mdi);
            void UnregisterTab(IntPtr tab);
            void SetTabOrder(IntPtr tab, IntPtr insertBefore);
            void SetTabActive(IntPtr tab, IntPtr mdi, uint reserved);
            void ThumbBarAddButtons(IntPtr hwnd, uint count, IntPtr buttons);
            void ThumbBarUpdateButtons(IntPtr hwnd, uint count, IntPtr buttons);
            void ThumbBarSetImageList(IntPtr hwnd, IntPtr imageList);
            void SetOverlayIcon(IntPtr hwnd, IntPtr icon, [MarshalAs(UnmanagedType.LPWStr)] string description);
            void SetThumbnailTooltip(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string tip);
            void SetThumbnailClip(IntPtr hwnd, IntPtr clip);
        }
    }
}

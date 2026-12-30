using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;

namespace DockPost.Platform
{
    /// <summary>Quale finestra di DockPost si vede in un punto dello schermo, tenendo conto di quelle che la coprono.</summary>
    internal static class WindowUnder
    {
        /// <summary>Per i controlli automatici, dove le finestre non sono sullo schermo.</summary>
        internal static Func<PixelPoint, TopLevel?>? ForChecks { get; set; }

        /// <summary>Una di <paramref name="ours"/>, o null se lì c'è altro.</summary>
        public static TopLevel? At(PixelPoint point, IEnumerable<TopLevel> ours)
        {
            if (ForChecks != null) return ForChecks(point);
            if (!OperatingSystem.IsWindows()) return null;
            var hwnd = WindowFromPoint(new NativePoint { X = point.X, Y = point.Y });
            if (hwnd == IntPtr.Zero) return null;
            hwnd = GetAncestor(hwnd, Root);
            return ours.FirstOrDefault(t => t.TryGetPlatformHandle()?.Handle == hwnd);
        }

        private const uint Root = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X, Y; }

        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(NativePoint point);

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
    }
}

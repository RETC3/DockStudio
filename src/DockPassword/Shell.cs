using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace DockPassword
{
    /// <summary>Le parti di Windows che Avalonia non offre. Fuori da Windows non fanno nulla.</summary>
    public static class Shell
    {
        // ---- Avvio con Windows ---------------------------------------------------------------------------

        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static bool StartsWithWindows
        {
            get
            {
                if (!OperatingSystem.IsWindows()) return false;
                using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                return key?.GetValue(AppInfo.Identity.Name) is string;
            }
            set
            {
                if (!OperatingSystem.IsWindows()) return;
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (value) key.SetValue(AppInfo.Identity.Name, $"\"{Environment.ProcessPath}\"");
                else key.DeleteValue(AppInfo.Identity.Name, throwOnMissingValue: false);
            }
        }

        // ---- Finestre ------------------------------------------------------------------------------------

        /// <summary>Falso se l'utente ha spento gli effetti di animazione di Windows.</summary>
        public static bool AnimationsEnabled
        {
            get
            {
                if (!OperatingSystem.IsWindows()) return true;
                int on = 1;
                return !SystemParametersInfoW(SPI_GETCLIENTAREAANIMATION, 0, ref on, 0) || on != 0;
            }
        }

        /// <summary>Toglie la finestra da Alt+Tab.</summary>
        public static void HideFromSwitcher(IntPtr window)
        {
            if (!OperatingSystem.IsWindows() || window == IntPtr.Zero) return;
            SetWindowLongPtrW(window, GWL_EXSTYLE, GetWindowLongPtrW(window, GWL_EXSTYLE) | WS_EX_TOOLWINDOW);
        }

        /// <summary>Vero se sullo schermo di <paramref name="window"/> c'è in primo piano un'app a schermo intero.</summary>
        public static bool IsFullScreenAppOver(IntPtr window)
        {
            if (!OperatingSystem.IsWindows()) return false;
            var front = GetForegroundWindow();
            if (front == IntPtr.Zero || front == window) return false;
            var name = new StringBuilder(64);
            GetClassNameW(front, name, name.Capacity);
            if (name.ToString() is "Progman" or "WorkerW") return false; // il desktop stesso
            // Una finestra ingrandita ha ancora la barra del titolo: non è a schermo intero.
            if ((GetWindowLongPtrW(front, GWL_STYLE) & WS_CAPTION) == WS_CAPTION) return false;
            var monitor = MonitorFromWindow(front, MONITOR_DEFAULTTONEAREST);
            if (monitor != MonitorFromWindow(window, MONITOR_DEFAULTTONEAREST)) return false;
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetWindowRect(front, out var r) || !GetMonitorInfoW(monitor, ref info)) return false;
            var m = info.Monitor;
            return r.Left <= m.Left && r.Top <= m.Top && r.Right >= m.Right && r.Bottom >= m.Bottom;
        }

        // ---- Appunti -------------------------------------------------------------------------------------

        /// <summary>
        /// Copia negli appunti. Un testo segreto resta fuori dalla cronologia di Windows (Win+V) e dalla
        /// sincronizzazione tra dispositivi. Restituisce il numero di versione degli appunti, o null se non riesce.
        /// </summary>
        public static uint? Copy(IntPtr window, string text, bool secret)
        {
            if (!OperatingSystem.IsWindows() || !Open(window)) return null;
            try
            {
                EmptyClipboard();
                if (!Put(CF_UNICODETEXT, Encoding.Unicode.GetBytes(text + "\0"))) return null;
                if (secret)
                {
                    Put(RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing"), new byte[4]);
                    Put(RegisterClipboardFormatW("CanIncludeInClipboardHistory"), new byte[4]);
                    Put(RegisterClipboardFormatW("CanUploadToCloudClipboard"), new byte[4]);
                }
            }
            finally { CloseClipboard(); }
            return GetClipboardSequenceNumber();
        }

        /// <summary>Svuota gli appunti solo se nel frattempo non è stato copiato altro.</summary>
        public static void ClearIfUnchanged(uint version)
        {
            if (!OperatingSystem.IsWindows() || GetClipboardSequenceNumber() != version || !Open(IntPtr.Zero)) return;
            try { EmptyClipboard(); }
            finally { CloseClipboard(); }
        }

        private static bool Open(IntPtr window)
        {
            // Un altro programma può tenere aperti gli appunti per un attimo.
            for (int i = 0; i < 10; i++)
            {
                if (OpenClipboard(window)) return true;
                Thread.Sleep(20);
            }
            return false;
        }

        private static bool Put(uint format, byte[] data)
        {
            var memory = GlobalAlloc(GMEM_MOVEABLE, (nuint)data.Length);
            if (memory == IntPtr.Zero) return false;
            Marshal.Copy(data, 0, GlobalLock(memory), data.Length);
            GlobalUnlock(memory);
            if (SetClipboardData(format, memory) != IntPtr.Zero) return true; // ora è di Windows
            GlobalFree(memory);
            return false;
        }

        private const uint SPI_GETCLIENTAREAANIMATION = 0x1042, CF_UNICODETEXT = 13, GMEM_MOVEABLE = 2, MONITOR_DEFAULTTONEAREST = 2;
        private const int GWL_STYLE = -16, GWL_EXSTYLE = -20;
        private const long WS_EX_TOOLWINDOW = 0x80, WS_CAPTION = 0xC00000;

        [StructLayout(LayoutKind.Sequential)]
        private struct Box { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        private struct MonitorInfo { public int Size; public Box Monitor, Work; public uint Flags; }

        [DllImport("user32.dll")] private static extern bool SystemParametersInfoW(uint action, uint param, ref int value, uint flags);
        [DllImport("user32.dll")] private static extern long GetWindowLongPtrW(IntPtr window, int index);
        [DllImport("user32.dll")] private static extern long SetWindowLongPtrW(IntPtr window, int index, long value);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassNameW(IntPtr window, StringBuilder name, int max);
        [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);
        [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr window, out Box rect);
        [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
        [DllImport("user32.dll")] private static extern bool EmptyClipboard();
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern IntPtr SetClipboardData(uint format, IntPtr memory);
        [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalAlloc(uint flags, nuint bytes);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalFree(IntPtr memory);
    }
}

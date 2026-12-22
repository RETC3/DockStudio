using System;
using System.Runtime.InteropServices;

namespace DockPassword.Checks
{
    /// <summary>
    /// Prova degli appunti veri di Windows in una window station separata, che ha appunti suoi: quelli di chi
    /// lancia i controlli non vengono toccati. Va eseguita in un processo a parte ("--appunti").
    /// </summary>
    internal static class ClipboardChecks
    {
        public static int Run()
        {
            var station = CreateWindowStationW(null, 0, 0x37F, IntPtr.Zero);
            if (station == IntPtr.Zero || !SetProcessWindowStation(station)) return Fail("window station separata");
            var desktop = CreateDesktopW("prova", null, IntPtr.Zero, 0, 0x1FF, IntPtr.Zero);
            if (desktop == IntPtr.Zero || !SetThreadDesktop(desktop)) return Fail("desktop separato");
            var window = CreateWindowExW(0, "STATIC", "", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (window == IntPtr.Zero) return Fail("finestra di prova");

            uint marker = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
            if (Shell.Copy(window, "Mela-42-prova", secret: true) is not { } first) return Fail("copia della password");
            if (Read() != "Mela-42-prova") return Fail("testo negli appunti");
            if (!IsClipboardFormatAvailable(marker)) return Fail("password esclusa dalla cronologia");
            Shell.ClearIfUnchanged(first);
            if (Read() != null) return Fail("appunti svuotati");

            if (Shell.Copy(window, "segreta", secret: true) is not { } second) return Fail("seconda copia");
            if (Shell.Copy(window, "altro testo", secret: false) == null) return Fail("copia normale");
            if (IsClipboardFormatAvailable(marker)) return Fail("un testo normale resta nella cronologia");
            Shell.ClearIfUnchanged(second);
            return Read() == "altro testo" ? 0 : Fail("il testo copiato dopo resta negli appunti");
        }

        private static int Fail(string what)
        {
            Console.WriteLine($"  ERRORE  {what} (codice Windows {Marshal.GetLastWin32Error()})");
            return 1;
        }

        private static string? Read()
        {
            if (!OpenClipboard(IntPtr.Zero)) return null;
            try
            {
                var data = GetClipboardData(13);
                if (data == IntPtr.Zero) return null;
                try { return Marshal.PtrToStringUni(GlobalLock(data)); }
                finally { GlobalUnlock(data); }
            }
            finally { CloseClipboard(); }
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowStationW(string? name, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetProcessWindowStation(IntPtr station);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateDesktopW(string name, string? device, IntPtr mode, uint flags, uint access, IntPtr security);
        [DllImport("user32.dll", SetLastError = true)] private static extern bool SetThreadDesktop(IntPtr desktop);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateWindowExW(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
        [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
        [DllImport("user32.dll")] private static extern bool OpenClipboard(IntPtr window);
        [DllImport("user32.dll")] private static extern bool CloseClipboard();
        [DllImport("user32.dll")] private static extern IntPtr GetClipboardData(uint format);
        [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr memory);
        [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr memory);
    }
}

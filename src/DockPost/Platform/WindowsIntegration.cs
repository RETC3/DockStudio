using System;
using System.Diagnostics;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace DockPost.Platform
{
    /// <summary>
    /// DockPost e Windows: avvio all'accesso (nell'area di notifica) e programma di posta per i link mailto:.
    /// La registrazione per i mailto: la fa l'installer (attività "Programma di posta"); qui si legge soltanto e si
    /// apre la pagina di Windows dove sceglierlo, perché solo l'utente può cambiare l'app predefinita.
    /// </summary>
    [SupportedOSPlatform("windows")]
    internal static class WindowsIntegration
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "DockPost";
        /// <summary>Stesso nome in installer/DockPost.iss.</summary>
        private const string MailtoProgId = "DockPost.mailto";

        public static bool StartsWithWindows
        {
            get
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey(RunKey);
                    return key?.GetValue(RunValue) is string;
                }
                catch { return false; }
            }
        }

        /// <summary>Avvio all'accesso a Windows, nascosto nell'area di notifica ("--tray").</summary>
        public static void SetStartsWithWindows(bool on)
        {
            try
            {
                using var key = Registry.CurrentUser.CreateSubKey(RunKey);
                if (on && Environment.ProcessPath is { } exe) key.SetValue(RunValue, $"\"{exe}\" --tray");
                else key.DeleteValue(RunValue, throwOnMissingValue: false);
            }
            catch { /* registro non scrivibile: l'interruttore torna com'era al prossimo avvio */ }
        }

        /// <summary>True se l'installer ha registrato DockPost tra i programmi di posta (link mailto:).</summary>
        public static bool IsRegisteredForMailto
        {
            get
            {
                try
                {
                    using var key = Registry.CurrentUser.OpenSubKey($@"Software\Classes\{MailtoProgId}\shell\open\command");
                    return key?.GetValue("") is string;
                }
                catch { return false; }
            }
        }

        /// <summary>Apre Impostazioni › App predefinite, dove si sceglie DockPost per la posta elettronica.</summary>
        public static void OpenDefaultApps()
        {
            try { Process.Start(new ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }); }
            catch { /* Impostazioni non disponibili: pazienza */ }
        }
    }
}

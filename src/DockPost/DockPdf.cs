using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DockStudio.Core;
using DockStudio.Core.Suite;
using DockStudio.Core.Updates;
using static DockPost.Text;

namespace DockPost
{
    /// <summary>DockPDF visto da DockPost: dov'è installato, come aprirci un file, come installarlo se manca.</summary>
    internal static class DockPdf
    {
        private static readonly AppIdentity Identity = new(
            Name: "DockPDF",
            SiteUrl: "https://getdockstudio.it/dockpdf",
            PagesUrl: "https://dockstudio.pages.dev/dockpdf",
            GitHubRepo: null,
            SetupAssetPattern: @"^DockPDF-Setup-[\d.]+\.exe$",
            EnvPrefix: "DOCKPDF",
            StatsUrl: AppIdentity.SuiteStatsUrl);

        // sostituibili nei controlli, che non devono aprire né installare niente
        internal static Func<string?> Find = FindExe;
        internal static Action<string, string> Launch = LaunchEditor;
        internal static Func<IProgress<double>, CancellationToken, Task> Install = InstallAsync;
        internal static Func<string> Folder = () => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DockPost");

        /// <summary>L'exe di DockPDF: dal registro della suite o, se non è mai stato aperto, dalle app installate.</summary>
        private static string? FindExe()
        {
            if (new SuiteRegistry().Find("DockPDF")?.ExePath is { } exe) return exe;
            return OperatingSystem.IsWindows() ? DockStudio.Core.Windows.InstalledApps.ExePath("DockPDF") : null;
        }

        private static void LaunchEditor(string exe, string pdf)
        {
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
            foreach (var a in new[] { "--tool", "edit", pdf }) psi.ArgumentList.Add(a);
            Process.Start(psi)?.Dispose();
        }

        /// <summary>
        /// Scarica l'ultima versione dal sito (controllandone dimensione e impronta) e la installa senza domande, per
        /// l'utente corrente. L'avanzamento è quello dello scaricamento; 1 = installazione in corso.
        /// </summary>
        private static async Task InstallAsync(IProgress<double> progress, CancellationToken ct)
        {
            var updates = new UpdateClient(Identity, typeof(DockPdf).Assembly);
            var release = await updates.CheckAsync(new Version(0, 0, 0), ct) ?? throw new InvalidOperationException(T("pdf.notFound"));
            var setup = await updates.DownloadSetupAsync(release, progress, ct);
            try
            {
                progress.Report(1);
                using var process = Process.Start(new ProcessStartInfo(setup, "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-") { UseShellExecute = false })
                    ?? throw new InvalidOperationException(T("pdf.notFound"));
                await process.WaitForExitAsync(ct);
                if (process.ExitCode != 0) throw new InvalidOperationException(F("pdf.exit", process.ExitCode));
            }
            finally
            {
                try { File.Delete(setup); } catch { /* resta nella cartella temporanea */ }
            }
        }

        /// <summary>
        /// Salva la copia da modificare in Documenti\DockPost, dove si ritrova dopo averla cambiata. Una copia già lì e
        /// ancora uguale si riusa; se è stata modificata non si tocca, e la nuova prende un numero.
        /// </summary>
        internal static string SaveCopy(string fileName, byte[] data)
        {
            var folder = Folder();
            Directory.CreateDirectory(folder);
            var name = new string(Path.GetFileNameWithoutExtension(fileName).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c).ToArray()).Trim(' ', '.');
            if (name.Length > 100) name = name[..100].Trim();
            if (name.Length == 0) name = "PDF";
            for (int n = 1; ; n++)
            {
                var path = Path.Combine(folder, n == 1 ? name + ".pdf" : $"{name} ({n}).pdf");
                if (File.Exists(path))
                {
                    if (Same(path, data)) return path;
                    continue;
                }
                File.WriteAllBytes(path, data);
                return path;
            }
        }

        private static bool Same(string path, byte[] data)
        {
            try { return new FileInfo(path).Length == data.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(data); }
            catch (IOException) { return false; } // aperta in un altro programma
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine;
using static DockPost.Text;

namespace DockPost.Views
{
    /// <summary>Modifica PDF nel nastro Home: compare quando il messaggio scelto ha un PDF allegato e lo apre in DockPDF.</summary>
    public sealed partial class MainWindow
    {
        private Control? _pdfGroup;
        private bool _installingPdf;

        private static bool IsPdf(AttachmentInfo a) =>
            a.FileName.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || a.ContentType.Equals("application/pdf", StringComparison.OrdinalIgnoreCase);

        /// <summary>I PDF del messaggio che si sta leggendo, se è l'unico scelto.</summary>
        private IReadOnlyList<AttachmentInfo> ShownPdfs() =>
            One is { } row && row.Id == _shownId && _reading.Content is { } content ? content.Attachments.Where(IsPdf).ToList() : Array.Empty<AttachmentInfo>();

        /// <summary>
        /// Il pulsante tiene il suo posto anche quando non si vede: scorrendo i messaggi gli altri pulsanti restano fermi.
        /// Nel nastro largo è grande, in un gruppo in fondo; in quello stretto è piccolo, sotto Altro.
        /// </summary>
        private Control PdfGroup() =>
            _pdfGroup = new StackPanel { Orientation = Orientation.Horizontal, Children = { Divider(), Group(T("home.groupPdf"), PdfButton(big: true)) } };

        private Button PdfButton(bool big)
        {
            var red = new SolidColorBrush(Color.Parse("#E0413A"));
            var edit = big ? Big(Icons.EditPdf, T("home.editPdf"), null, iconBrush: red) : Small(Icons.EditPdf, T("home.editPdf"), null);
            if (!big) ((TextBlock)((StackPanel)edit.Content!).Children[0]).Foreground = red;
            ToolTip.SetTip(edit, T("home.editPdfTip"));
            var choose = Menu(m =>
            {
                foreach (var pdf in ShownPdfs()) m.Items.Add(Item(pdf.FileName, async () => await EditPdf(pdf), icon: Icons.Glyph(Icons.EditPdf, 13)));
            });
            edit.Click += async (_, _) =>
            {
                var pdfs = ShownPdfs();
                if (pdfs.Count == 1) await EditPdf(pdfs[0]);
                else if (pdfs.Count > 1) choose.ShowAt(edit);
            };
            _pdfGroup = edit;
            return edit;
        }

        private void UpdatePdfButton()
        {
            if (_pdfGroup == null) return;
            bool any = ShownPdfs().Count > 0;
            _pdfGroup.Opacity = any ? 1 : 0;
            _pdfGroup.IsEnabled = _pdfGroup.IsHitTestVisible = any;
        }

        private async Task EditPdf(AttachmentInfo pdf)
        {
            if (_reading.Content is not { } content) return;
            if (_installingPdf) { _status.Text = T("pdf.busy"); return; }
            await Run(async () =>
            {
                using var data = new MemoryStream();
                content.WriteAttachment(pdf.Index, data);
                var exe = DockPdf.Find();
                if (exe == null)
                {
                    var ask = new ConfirmWindow(T("pdf.installTitle"), T("pdf.installBody"), T("pdf.install"), F("pdf.installDetail", pdf.FileName));
                    if (!await ask.ShowDialog<bool>(this)) return;
                    exe = await InstallDockPdf();
                    if (exe == null) return;
                }
                var copy = DockPdf.SaveCopy(pdf.FileName, data.ToArray());
                DockPdf.Launch(exe, copy);
                _status.Text = F("pdf.opened", copy);
            });
        }

        /// <summary>Installa DockPDF mostrando l'avanzamento in basso; null (con il motivo in basso) se non riesce.</summary>
        private async Task<string?> InstallDockPdf()
        {
            _installingPdf = true;
            try
            {
                int shown = -1;
                _status.Text = F("pdf.downloading", 0);
                var progress = new Progress<double>(p =>
                {
                    int percent = (int)(p * 100);
                    if (!_installingPdf || percent == shown) return;
                    shown = percent;
                    _status.Text = percent >= 100 ? T("pdf.installing") : F("pdf.downloading", percent);
                });
                await DockPdf.Install(progress, CancellationToken.None);
                if (DockPdf.Find() is { } exe) return exe;
                _status.Text = F("pdf.failed", T("pdf.notFound"));
            }
            catch (Exception ex) { _status.Text = F("pdf.failed", ex.Message); }
            finally { _installingPdf = false; }
            return null;
        }

        internal Control? PdfGroupForChecks => _pdfGroup;
        internal Task EditPdfForChecks() => EditPdf(ShownPdfs()[0]);
    }
}

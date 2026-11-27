using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Threading;
using DockPDF.Engine;

namespace DockPDF.Platform
{
    /// <summary>Come mettere la pagina sul foglio.</summary>
    public enum PrintScale
    {
        /// <summary>Riduce le pagine più grandi del foglio, le altre restano a grandezza reale.</summary>
        ShrinkLarge,

        /// <summary>Adatta sempre la pagina all'area stampabile.</summary>
        Fit,

        /// <summary>Grandezza reale (quello che esce dal foglio si perde).</summary>
        Actual,
    }

    /// <summary>Una stampa da fare: stampante, pagine (indici da 0), copie e adattamento.</summary>
    public sealed record PrintJob(string Printer, IReadOnlyList<int> Pages, int Copies, PrintScale Scale, bool AutoRotate, bool Grayscale, byte[]? DevMode);

    /// <summary>
    /// Stampa con Windows (GDI): ogni pagina si disegna con PDFium alla risoluzione della stampante e si manda come
    /// immagine. Così escono uguali a come si vedono anche i moduli compilati e le firme.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static unsafe class Printing
    {
        /// <summary>Le stampanti installate e quella predefinita.</summary>
        public static (IReadOnlyList<string> Printers, string? Default) Printers()
        {
            var list = new List<string>();
            const uint flags = 2 | 4; // PRINTER_ENUM_LOCAL | PRINTER_ENUM_CONNECTIONS
            EnumPrintersW(flags, null, 4, null, 0, out uint needed, out _);
            if (needed > 0)
            {
                var buffer = Marshal.AllocHGlobal((int)needed);
                try
                {
                    if (EnumPrintersW(flags, null, 4, (byte*)buffer, needed, out _, out uint count))
                    {
                        var info = (PrinterInfo4*)buffer;
                        for (int i = 0; i < count; i++)
                            if (Marshal.PtrToStringUni(info[i].PrinterName) is { Length: > 0 } name) list.Add(name);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(buffer);
                }
            }
            string? def = null;
            uint size = 0;
            GetDefaultPrinterW(null, ref size);
            if (size > 0)
            {
                var chars = new char[size];
                fixed (char* c = chars)
                    if (GetDefaultPrinterW(c, ref size)) def = new string(c, 0, (int)Math.Max(0, size - 1));
            }
            list.Sort(StringComparer.CurrentCultureIgnoreCase);
            return (list, def);
        }

        /// <summary>
        /// Le proprietà della stampante (carta, fronte/retro, colore…) nella finestra del suo driver. Restituisce le
        /// impostazioni scelte, o null se si annulla.
        /// </summary>
        public static byte[]? EditProperties(IntPtr owner, string printer, byte[]? current)
        {
            if (!OpenPrinterW(printer, out var handle, IntPtr.Zero)) return null;
            try
            {
                int size = DocumentPropertiesW(owner, handle, printer, null, null, 0);
                if (size <= 0) return null;
                var output = new byte[size];
                fixed (byte* o = output)
                fixed (byte* i = current)
                {
                    const int DM_IN_BUFFER = 8, DM_IN_PROMPT = 4, DM_OUT_BUFFER = 2;
                    int mode = DM_OUT_BUFFER | DM_IN_PROMPT | (current != null ? DM_IN_BUFFER : 0);
                    const int IDOK = 1;
                    return DocumentPropertiesW(owner, handle, printer, o, i, mode) == IDOK ? output : null;
                }
            }
            finally
            {
                ClosePrinter(handle);
            }
        }

        /// <summary>
        /// Stampa. <paramref name="progress"/> riceve il numero di fogli già mandati. Restituisce false se la stampa
        /// non è partita o è stata annullata.
        /// </summary>
        public static bool Print(PdfFile file, string documentName, PrintJob job, Action<int>? progress, CancellationToken cancel)
        {
            IntPtr hdc;
            fixed (byte* dm = job.DevMode)
                hdc = CreateDCW("WINSPOOL", job.Printer, null, dm);
            if (hdc == IntPtr.Zero) throw new InvalidOperationException(Text.F("print.cannotOpen", job.Printer));
            try
            {
                int dpiX = GetDeviceCaps(hdc, 88), dpiY = GetDeviceCaps(hdc, 90); // LOGPIXELSX/Y
                int areaW = GetDeviceCaps(hdc, 8), areaH = GetDeviceCaps(hdc, 10); // HORZRES/VERTRES: area stampabile
                if (dpiX <= 0 || dpiY <= 0 || areaW <= 0 || areaH <= 0) throw new InvalidOperationException(Text.F("print.cannotOpen", job.Printer));
                SetStretchBltMode(hdc, 4); // HALFTONE
                SetBrushOrgEx(hdc, 0, 0, null);

                fixed (char* name = documentName + "\0")
                {
                    var info = new DocInfo { Size = sizeof(DocInfo), DocName = name };
                    if (StartDocW(hdc, &info) <= 0) return false;
                }
                int sent = 0;
                try
                {
                    for (int copy = 0; copy < Math.Max(1, job.Copies); copy++)
                        foreach (int index in job.Pages)
                        {
                            if (cancel.IsCancellationRequested)
                            {
                                AbortDoc(hdc);
                                return false;
                            }
                            PrintPage(file, index, hdc, job, dpiX, dpiY, areaW, areaH);
                            progress?.Invoke(++sent);
                        }
                }
                catch
                {
                    AbortDoc(hdc);
                    throw;
                }
                EndDoc(hdc);
                return true;
            }
            finally
            {
                DeleteDC(hdc);
            }
        }

        private static void PrintPage(PdfFile file, int index, IntPtr hdc, PrintJob job, int dpiX, int dpiY, int areaW, int areaH)
        {
            var (pw, ph) = file.PageSize(index); // punti, già girati
            // pagina orizzontale su foglio verticale (o viceversa): si gira per occupare meglio il foglio
            int rotation = job.AutoRotate && (pw > ph) != (areaW > areaH) ? 90 : 0;
            if (rotation != 0) (pw, ph) = (ph, pw);
            double naturalW = pw / 72.0 * dpiX, naturalH = ph / 72.0 * dpiY;
            double scale = job.Scale switch
            {
                PrintScale.Fit => Math.Min(areaW / naturalW, areaH / naturalH),
                PrintScale.Actual => 1,
                _ => Math.Min(1, Math.Min(areaW / naturalW, areaH / naturalH)),
            };
            int w = Math.Max(1, (int)Math.Round(naturalW * scale)), h = Math.Max(1, (int)Math.Round(naturalH * scale));
            int x = (areaW - w) / 2, y = (areaH - h) / 2;

            // L'immagine al massimo a 300 punti per pollice: di più non si vede e occupa troppa memoria.
            double limit = Math.Min(1, 300.0 / Math.Max(dpiX, dpiY));
            int renderW = Math.Max(1, (int)Math.Round(w * limit));
            using var bitmap = file.Render(index, renderW, rotation, forPrinting: true);
            if (job.Grayscale) ToGray(bitmap);

            if (StartPage(hdc) <= 0) throw new InvalidOperationException(Text.T("print.failed"));
            var header = new BitmapInfoHeader
            {
                Size = sizeof(BitmapInfoHeader),
                Width = bitmap.Width,
                Height = -bitmap.Height, // dall'alto in basso
                Planes = 1,
                BitCount = 32,
                Compression = 0, // BI_RGB
            };
            int lines = StretchDIBits(hdc, x, y, w, h, 0, 0, bitmap.Width, bitmap.Height, (void*)bitmap.GetPixels(), &header, 0, 0x00CC0020);
            if (EndPage(hdc) <= 0 || lines == 0) throw new InvalidOperationException(Text.T("print.failed"));
        }

        private static void ToGray(SkiaSharp.SKBitmap bitmap)
        {
            var p = (byte*)bitmap.GetPixels();
            int count = bitmap.Width * bitmap.Height;
            for (int i = 0; i < count; i++, p += 4)
            {
                byte g = (byte)((p[0] * 29 + p[1] * 150 + p[2] * 77) >> 8);
                p[0] = p[1] = p[2] = g;
            }
        }

        // ---- Win32 --------------------------------------------------------------------------------------

        [StructLayout(LayoutKind.Sequential)]
        private struct PrinterInfo4
        {
            public IntPtr PrinterName;
            public IntPtr ServerName;
            public uint Attributes;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DocInfo
        {
            public int Size;
            public char* DocName;
            public char* Output;
            public char* DataType;
            public uint Type;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct BitmapInfoHeader
        {
            public int Size;
            public int Width;
            public int Height;
            public short Planes;
            public short BitCount;
            public int Compression;
            public int SizeImage;
            public int XPelsPerMeter;
            public int YPelsPerMeter;
            public int ClrUsed;
            public int ClrImportant;
        }

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool EnumPrintersW(uint flags, string? name, uint level, byte* buffer, uint size, out uint needed, out uint returned);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetDefaultPrinterW(char* buffer, ref uint size);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool OpenPrinterW(string name, out IntPtr handle, IntPtr defaults);

        [DllImport("winspool.drv")]
        private static extern bool ClosePrinter(IntPtr handle);

        [DllImport("winspool.drv", CharSet = CharSet.Unicode)]
        private static extern int DocumentPropertiesW(IntPtr hwnd, IntPtr printer, string device, byte* output, byte* input, int mode);

        [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr CreateDCW(string driver, string device, string? output, byte* devMode);

        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern int GetDeviceCaps(IntPtr hdc, int index);
        [DllImport("gdi32.dll")] private static extern int StartDocW(IntPtr hdc, DocInfo* info);
        [DllImport("gdi32.dll")] private static extern int EndDoc(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern int AbortDoc(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern int StartPage(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern int EndPage(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr hdc, int mode);
        [DllImport("gdi32.dll")] private static extern bool SetBrushOrgEx(IntPtr hdc, int x, int y, void* previous);

        [DllImport("gdi32.dll")]
        private static extern int StretchDIBits(IntPtr hdc, int x, int y, int w, int h, int sx, int sy, int sw, int sh, void* bits, BitmapInfoHeader* info, uint usage, uint rop);
    }
}

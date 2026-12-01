using System;
using System.IO;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace DockPDF.Engine
{
    /// <summary>
    /// Le poche funzioni di PDFium che servono a DockPDF. PDFium non è sicuro tra più thread: ogni chiamata
    /// passa da <see cref="Sync"/>.
    /// </summary>
    internal static unsafe class Pdfium
    {
        private const string Lib = "pdfium";

        public static readonly object Sync = new();

        // Errori di FPDF_GetLastError
        public const uint ErrPassword = 4;
        public const uint ErrFormat = 3;
        public const uint ErrFile = 2;

        // Opzioni di disegno
        public const int FPDF_ANNOT = 0x01;
        public const int FPDF_LCD_TEXT = 0x02;
        public const int FPDF_PRINTING = 0x800;

        public const int FPDFBitmap_BGRA = 4;

        // Opzioni di salvataggio
        public const uint FPDF_REMOVE_SECURITY = 3;

        static Pdfium()
        {
            lock (Sync) FPDF_InitLibrary();
        }

        /// <summary>Si chiama prima di tutto il resto, per inizializzare la libreria una sola volta.</summary>
        public static void EnsureLoaded() => RuntimeHelpers.RunClassConstructor(typeof(Pdfium).TypeHandle);

        [DllImport(Lib)] private static extern void FPDF_InitLibrary();
        [DllImport(Lib)] public static extern uint FPDF_GetLastError();

        [DllImport(Lib)] public static extern IntPtr FPDF_LoadMemDocument64(void* data, nuint size, byte* password);
        [DllImport(Lib)] public static extern void FPDF_CloseDocument(IntPtr document);
        [DllImport(Lib)] public static extern int FPDF_GetPageCount(IntPtr document);
        [DllImport(Lib)] public static extern int FPDF_GetSecurityHandlerRevision(IntPtr document);

        [DllImport(Lib)] public static extern IntPtr FPDF_LoadPage(IntPtr document, int index);
        [DllImport(Lib)] public static extern void FPDF_ClosePage(IntPtr page);
        [DllImport(Lib)] public static extern float FPDF_GetPageWidthF(IntPtr page);
        [DllImport(Lib)] public static extern float FPDF_GetPageHeightF(IntPtr page);

        [DllImport(Lib)] public static extern IntPtr FPDFBitmap_CreateEx(int width, int height, int format, void* firstScan, int stride);
        [DllImport(Lib)] public static extern void FPDFBitmap_Destroy(IntPtr bitmap);
        [DllImport(Lib)] public static extern int FPDFBitmap_FillRect(IntPtr bitmap, int left, int top, int width, int height, uint color);
        [DllImport(Lib)] public static extern void FPDF_RenderPageBitmap(IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

        [DllImport(Lib)] public static extern IntPtr FPDFText_LoadPage(IntPtr page);
        [DllImport(Lib)] public static extern void FPDFText_ClosePage(IntPtr textPage);
        [DllImport(Lib)] public static extern int FPDFText_CountChars(IntPtr textPage);
        [DllImport(Lib)] public static extern int FPDFText_GetText(IntPtr textPage, int start, int count, ushort* result);

        [DllImport(Lib)] public static extern int FPDF_SaveAsCopy(IntPtr document, FileWrite* writer, uint flags);

        public const uint FPDF_NO_INCREMENTAL = 2;

        // Geometria della pagina
        [DllImport(Lib)] public static extern int FPDFPage_GetRotation(IntPtr page);
        [DllImport(Lib)] public static extern int FPDFPage_GetCropBox(IntPtr page, float* left, float* bottom, float* right, float* top);
        [DllImport(Lib)] public static extern int FPDFPage_GetMediaBox(IntPtr page, float* left, float* bottom, float* right, float* top);

        // Oggetti della pagina (per modificare il testo esistente)
        public const int FPDF_PAGEOBJ_TEXT = 1;

        [StructLayout(LayoutKind.Sequential)]
        public struct FsMatrix
        {
            public float A, B, C, D, E, F;
        }

        [DllImport(Lib)] public static extern int FPDFPage_CountObjects(IntPtr page);
        [DllImport(Lib)] public static extern IntPtr FPDFPage_GetObject(IntPtr page, int index);
        [DllImport(Lib)] public static extern int FPDFPageObj_GetType(IntPtr obj);
        [DllImport(Lib)] public static extern int FPDFPageObj_GetBounds(IntPtr obj, float* left, float* bottom, float* right, float* top);
        [DllImport(Lib)] public static extern int FPDFPageObj_GetMatrix(IntPtr obj, FsMatrix* matrix);
        [DllImport(Lib)] public static extern int FPDFPageObj_GetFillColor(IntPtr obj, uint* r, uint* g, uint* b, uint* a);
        [DllImport(Lib)] public static extern CULong FPDFTextObj_GetText(IntPtr obj, IntPtr textPage, ushort* buffer, CULong length);
        [DllImport(Lib)] public static extern int FPDFTextObj_GetFontSize(IntPtr obj, float* size);
        [DllImport(Lib)] public static extern IntPtr FPDFTextObj_GetFont(IntPtr obj);
        [DllImport(Lib)] public static extern nuint FPDFFont_GetBaseFontName(IntPtr font, byte* buffer, nuint length);
        [DllImport(Lib)] public static extern int FPDFFont_GetWeight(IntPtr font);
        [DllImport(Lib)] public static extern int FPDFPage_RemoveObject(IntPtr page, IntPtr obj);
        [DllImport(Lib)] public static extern void FPDFPageObj_Destroy(IntPtr obj);
        [DllImport(Lib)] public static extern int FPDFPage_GenerateContent(IntPtr page);

        // Ambiente dei moduli: serve a disegnare i campi (valori compilati, firme visibili)
        [DllImport(Lib)] public static extern IntPtr FPDFDOC_InitFormFillEnvironment(IntPtr document, void* formInfo);
        [DllImport(Lib)] public static extern void FPDFDOC_ExitFormFillEnvironment(IntPtr form);
        [DllImport(Lib)] public static extern void FORM_OnAfterLoadPage(IntPtr page, IntPtr form);
        [DllImport(Lib)] public static extern void FORM_OnBeforeClosePage(IntPtr page, IntPtr form);
        [DllImport(Lib)] public static extern void FPDF_FFLDraw(IntPtr form, IntPtr bitmap, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

        // Testo nuovo (invisibile, per l'OCR)
        [DllImport(Lib)] public static extern IntPtr FPDFPageObj_NewTextObj(IntPtr document, [MarshalAs(UnmanagedType.LPStr)] string font, float size);
        [DllImport(Lib)] public static extern int FPDFText_SetText(IntPtr textObject, char* text);
        [DllImport(Lib)] public static extern int FPDFTextObj_SetTextRenderMode(IntPtr textObject, int mode);
        public const int FPDF_TEXTRENDERMODE_INVISIBLE = 3;

        // Pagine di un altro PDF incollate come oggetti (le aggiunte disegnate con PDFsharp)
        [DllImport(Lib)] public static extern IntPtr FPDF_NewXObjectFromPage(IntPtr destination, IntPtr source, int sourcePage);
        [DllImport(Lib)] public static extern void FPDF_CloseXObject(IntPtr xobject);
        [DllImport(Lib)] public static extern IntPtr FPDF_NewFormObjectFromXObject(IntPtr xobject);
        [DllImport(Lib)] public static extern void FPDFPageObj_Transform(IntPtr obj, double a, double b, double c, double d, double e, double f);
        [DllImport(Lib)] public static extern void FPDFPage_InsertObject(IntPtr page, IntPtr obj);
        [DllImport(Lib)] public static extern int FPDFPage_InsertObjectAtIndex(IntPtr page, IntPtr obj, nuint index);

        // Immagini già nella pagina e ritaglio
        public const int FPDF_PAGEOBJ_IMAGE = 3;
        public const int FPDF_PAGEOBJ_FORM = 5;
        [DllImport(Lib)] public static extern int FPDFPageObj_SetMatrix(IntPtr obj, FsMatrix* matrix);
        [DllImport(Lib)] public static extern void FPDFPageObj_TransformClipPath(IntPtr obj, double a, double b, double c, double d, double e, double f);
        [DllImport(Lib)] public static extern IntPtr FPDFImageObj_GetBitmap(IntPtr obj);
        [DllImport(Lib)] public static extern IntPtr FPDFImageObj_GetRenderedBitmap(IntPtr document, IntPtr page, IntPtr obj);
        [DllImport(Lib)] public static extern int FPDFImageObj_SetBitmap(IntPtr* pages, int count, IntPtr obj, IntPtr bitmap);
        [DllImport(Lib)] public static extern int FPDFBitmap_GetFormat(IntPtr bitmap);
        [DllImport(Lib)] public static extern void* FPDFBitmap_GetBuffer(IntPtr bitmap);
        [DllImport(Lib)] public static extern int FPDFBitmap_GetWidth(IntPtr bitmap);
        [DllImport(Lib)] public static extern int FPDFBitmap_GetHeight(IntPtr bitmap);
        [DllImport(Lib)] public static extern int FPDFBitmap_GetStride(IntPtr bitmap);
        [DllImport(Lib)] public static extern void FPDFPage_SetCropBox(IntPtr page, float left, float bottom, float right, float top);

        // Contenuto marcato (/Artifact … BDC): intestazioni, filigrane e sfondi
        [DllImport(Lib, CharSet = CharSet.Ansi)] public static extern IntPtr FPDFPageObj_AddMark(IntPtr obj, [MarshalAs(UnmanagedType.LPStr)] string name);
        [DllImport(Lib)] public static extern int FPDFPageObj_CountMarks(IntPtr obj);
        [DllImport(Lib)] public static extern IntPtr FPDFPageObj_GetMark(IntPtr obj, CULong index);
        [DllImport(Lib)] public static extern int FPDFPageObjMark_GetName(IntPtr mark, ushort* buffer, CULong length, CULong* outLength);
        [DllImport(Lib, CharSet = CharSet.Ansi)] public static extern int FPDFPageObjMark_GetParamStringValue(IntPtr mark, [MarshalAs(UnmanagedType.LPStr)] string key, ushort* buffer, CULong length, CULong* outLength);
        [DllImport(Lib, CharSet = CharSet.Ansi)] public static extern int FPDFPageObjMark_SetStringParam(IntPtr document, IntPtr obj, IntPtr mark, [MarshalAs(UnmanagedType.LPStr)] string key, [MarshalAs(UnmanagedType.LPStr)] string value);

        // Firme digitali già presenti
        [DllImport(Lib)] public static extern int FPDF_GetSignatureCount(IntPtr document);
        [DllImport(Lib)] public static extern IntPtr FPDF_GetSignatureObject(IntPtr document, int index);
        [DllImport(Lib)] public static extern CULong FPDFSignatureObj_GetContents(IntPtr signature, byte* buffer, CULong length);
        [DllImport(Lib)] public static extern CULong FPDFSignatureObj_GetByteRange(IntPtr signature, int* buffer, CULong length);
        [DllImport(Lib)] public static extern CULong FPDFSignatureObj_GetSubFilter(IntPtr signature, byte* buffer, CULong length);
        [DllImport(Lib)] public static extern CULong FPDFSignatureObj_GetTime(IntPtr signature, byte* buffer, CULong length);

        // Lettura: ricerca e selezione del testo
        public const uint FPDF_MATCHCASE = 1;
        public const uint FPDF_MATCHWHOLEWORD = 2;

        [DllImport(Lib)] public static extern IntPtr FPDFText_FindStart(IntPtr textPage, ushort* findWhat, uint flags, int startIndex);
        [DllImport(Lib)] public static extern int FPDFText_FindNext(IntPtr handle);
        [DllImport(Lib)] public static extern int FPDFText_GetSchResultIndex(IntPtr handle);
        [DllImport(Lib)] public static extern int FPDFText_GetSchCount(IntPtr handle);
        [DllImport(Lib)] public static extern void FPDFText_FindClose(IntPtr handle);
        [DllImport(Lib)] public static extern int FPDFText_CountRects(IntPtr textPage, int start, int count);
        [DllImport(Lib)] public static extern int FPDFText_GetRect(IntPtr textPage, int index, double* left, double* top, double* right, double* bottom);
        [DllImport(Lib)] public static extern int FPDFText_GetCharIndexAtPos(IntPtr textPage, double x, double y, double xTolerance, double yTolerance);
        [DllImport(Lib)] public static extern int FPDFText_GetCharBox(IntPtr textPage, int index, double* left, double* right, double* bottom, double* top);

        // Segnalibri, link e azioni
        public const uint PDFACTION_GOTO = 1;
        public const uint PDFACTION_URI = 3;

        [StructLayout(LayoutKind.Sequential)]
        public struct FsRectF
        {
            public float Left, Top, Right, Bottom;
        }

        [DllImport(Lib)] public static extern IntPtr FPDFBookmark_GetFirstChild(IntPtr document, IntPtr bookmark);
        [DllImport(Lib)] public static extern IntPtr FPDFBookmark_GetNextSibling(IntPtr document, IntPtr bookmark);
        [DllImport(Lib)] public static extern CULong FPDFBookmark_GetTitle(IntPtr bookmark, void* buffer, CULong length);
        [DllImport(Lib)] public static extern IntPtr FPDFBookmark_GetDest(IntPtr document, IntPtr bookmark);
        [DllImport(Lib)] public static extern IntPtr FPDFBookmark_GetAction(IntPtr bookmark);
        [DllImport(Lib)] public static extern int FPDFDest_GetDestPageIndex(IntPtr document, IntPtr dest);
        [DllImport(Lib)] public static extern CULong FPDFAction_GetType(IntPtr action);
        [DllImport(Lib)] public static extern IntPtr FPDFAction_GetDest(IntPtr document, IntPtr action);
        [DllImport(Lib)] public static extern CULong FPDFAction_GetURIPath(IntPtr document, IntPtr action, void* buffer, CULong length);
        [DllImport(Lib)] public static extern int FPDFLink_Enumerate(IntPtr page, int* startPos, IntPtr* linkAnnot);
        [DllImport(Lib)] public static extern int FPDFLink_GetAnnotRect(IntPtr linkAnnot, FsRectF* rect);
        [DllImport(Lib)] public static extern IntPtr FPDFLink_GetDest(IntPtr document, IntPtr link);
        [DllImport(Lib)] public static extern IntPtr FPDFLink_GetAction(IntPtr link);

        // Annotazioni (per nascondere quelle che si stanno modificando)
        public const int FPDF_ANNOT_FLAG_HIDDEN = 2;
        [DllImport(Lib)] public static extern int FPDFPage_GetAnnotCount(IntPtr page);
        [DllImport(Lib)] public static extern IntPtr FPDFPage_GetAnnot(IntPtr page, int index);
        [DllImport(Lib)] public static extern void FPDFPage_CloseAnnot(IntPtr annot);
        [DllImport(Lib)] public static extern int FPDFAnnot_GetFlags(IntPtr annot);
        [DllImport(Lib)] public static extern int FPDFAnnot_SetFlags(IntPtr annot, int flags);

        // Oscuramento (redazione) e allegati nuovi
        public const int FPDF_PAGEOBJ_PATH = 2;
        public const int FPDF_FILLMODE_WINDING = 2;
        [DllImport(Lib)] public static extern int FPDFAnnot_GetRect(IntPtr annot, FsRectF* rect);
        [DllImport(Lib)] public static extern int FPDFPage_RemoveAnnot(IntPtr page, int index);
        [DllImport(Lib)] public static extern IntPtr FPDFText_GetTextObject(IntPtr textPage, int index);
        [DllImport(Lib)] public static extern uint FPDFText_GetUnicode(IntPtr textPage, int index);
        [DllImport(Lib)] public static extern int FPDFText_GetCharOrigin(IntPtr textPage, int index, double* x, double* y);
        [DllImport(Lib)] public static extern IntPtr FPDFPageObj_CreateTextObj(IntPtr document, IntPtr font, float size);
        [DllImport(Lib)] public static extern int FPDFTextObj_GetTextRenderMode(IntPtr textObject);
        [DllImport(Lib)] public static extern int FPDFPageObj_SetFillColor(IntPtr obj, uint r, uint g, uint b, uint a);
        [DllImport(Lib)] public static extern int FPDFPageObj_GetStrokeColor(IntPtr obj, uint* r, uint* g, uint* b, uint* a);
        [DllImport(Lib)] public static extern int FPDFPageObj_SetStrokeColor(IntPtr obj, uint r, uint g, uint b, uint a);
        [DllImport(Lib)] public static extern IntPtr FPDFPageObj_CreateNewRect(float x, float y, float w, float h);
        [DllImport(Lib)] public static extern int FPDFPath_SetDrawMode(IntPtr path, int fillMode, int stroke);
        [DllImport(Lib)] public static extern IntPtr FPDFDoc_AddAttachment(IntPtr document, ushort* name);
        [DllImport(Lib)] public static extern int FPDFAttachment_SetFile(IntPtr attachment, IntPtr document, void* contents, CULong length);
        [DllImport(Lib)] public static extern int FPDFDoc_DeleteAttachment(IntPtr document, int index);
        [DllImport(Lib)] public static extern uint FPDF_GetDocPermissions(IntPtr document);

        // Allegati, proprietà, etichette delle pagine
        [DllImport(Lib)] public static extern int FPDFDoc_GetAttachmentCount(IntPtr document);
        [DllImport(Lib)] public static extern IntPtr FPDFDoc_GetAttachment(IntPtr document, int index);
        [DllImport(Lib)] public static extern CULong FPDFAttachment_GetName(IntPtr attachment, ushort* buffer, CULong length);
        [DllImport(Lib)] public static extern int FPDFAttachment_GetFile(IntPtr attachment, void* buffer, CULong length, CULong* outLength);
        [DllImport(Lib, CharSet = CharSet.Ansi)] public static extern CULong FPDF_GetMetaText(IntPtr document, [MarshalAs(UnmanagedType.LPStr)] string tag, void* buffer, CULong length);
        [DllImport(Lib)] public static extern int FPDF_GetFileVersion(IntPtr document, int* version);
        [DllImport(Lib)] public static extern CULong FPDF_GetPageLabel(IntPtr document, int index, void* buffer, CULong length);

        // Stampa (solo Windows): disegno diretto sul contesto della stampante
        [DllImport(Lib)] public static extern void FPDF_RenderPage(IntPtr hdc, IntPtr page, int startX, int startY, int sizeX, int sizeY, int rotate, int flags);

        /// <summary>
        /// FPDF_FILEWRITE di PDFium più, in coda, il riferimento allo stream di destinazione: PDFium passa
        /// indietro il puntatore alla struttura, da cui si ritrova lo stream.
        /// </summary>
        [StructLayout(LayoutKind.Sequential)]
        public struct FileWrite
        {
            public int Version;
            public delegate* unmanaged<FileWrite*, void*, CULong, int> WriteBlock;
            public IntPtr Stream;
        }

        [UnmanagedCallersOnly]
        private static int WriteBlock(FileWrite* self, void* data, CULong size)
        {
            try
            {
                var stream = (Stream)GCHandle.FromIntPtr(self->Stream).Target!;
                stream.Write(new ReadOnlySpan<byte>(data, checked((int)size.Value)));
                return 1;
            }
            catch
            {
                return 0;
            }
        }

        /// <summary>Salva il documento in <paramref name="output"/> con le opzioni di FPDF_SaveAsCopy.</summary>
        public static bool SaveAsCopy(IntPtr document, Stream output, uint flags)
        {
            var handle = GCHandle.Alloc(output);
            try
            {
                var writer = new FileWrite
                {
                    Version = 1,
                    WriteBlock = &WriteBlock,
                    Stream = GCHandle.ToIntPtr(handle),
                };
                return FPDF_SaveAsCopy(document, &writer, flags) != 0;
            }
            finally
            {
                handle.Free();
            }
        }
    }
}

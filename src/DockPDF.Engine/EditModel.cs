using System;
using System.Collections.Generic;
using System.Linq;

namespace DockPDF.Engine
{
    // Tutte le coordinate delle modifiche sono "come si vede la pagina": punti (1/72 di pollice), origine in alto a
    // sinistra, pagina già girata secondo la sua rotazione. È lo stesso spazio delle immagini di PdfFile.Render.

    /// <summary>Un punto sulla pagina, come la si vede.</summary>
    public readonly record struct PagePoint(double X, double Y);

    /// <summary>Un rettangolo sulla pagina, come la si vede.</summary>
    public readonly record struct PageRect(double X, double Y, double Width, double Height)
    {
        public double Right => X + Width;
        public double Bottom => Y + Height;

        public bool Contains(double x, double y) => x >= X && x <= Right && y >= Y && y <= Bottom;

        public static PageRect FromCorners(double x1, double y1, double x2, double y2) =>
            new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Abs(x2 - x1), Math.Abs(y2 - y1));
    }

    /// <summary>Colore ARGB (0xAARRGGBB).</summary>
    public readonly record struct Argb(uint Value)
    {
        public byte A => (byte)(Value >> 24);
        public byte R => (byte)(Value >> 16);
        public byte G => (byte)(Value >> 8);
        public byte B => (byte)Value;

        public static Argb FromRgb(byte r, byte g, byte b, byte a = 255) => new((uint)(a << 24 | r << 16 | g << 8 | b));

        public static readonly Argb Black = new(0xFF000000);
        public static readonly Argb White = new(0xFFFFFFFF);
        public static readonly Argb Transparent = new(0);
    }

    /// <summary>Famiglie di caratteri disponibili per scrivere sui PDF (vedi <see cref="PdfFonts"/>).</summary>
    public enum FontFamilyKind
    {
        Sans,
        Serif,
        Mono,

        /// <summary>Corsivo a mano, per le firme scritte.</summary>
        Script,
    }

    /// <summary>Una modifica da applicare a una pagina.</summary>
    public abstract record EditItem(int Page);

    /// <summary>Testo nuovo. Il riquadro dà la posizione (in alto a sinistra) e la larghezza per andare a capo.</summary>
    public sealed record TextItem(int Page, PageRect Box, string Text, FontFamilyKind Family, double Size, Argb Color,
        bool Bold = false, bool Italic = false) : EditItem(Page);

    /// <summary>Rettangolo: bordo, riempimento o entrambi. Evidenziatore e bianchetto sono rettangoli.</summary>
    public sealed record ShapeItem(int Page, PageRect Box, Argb Stroke, Argb Fill, double StrokeWidth, bool Ellipse = false,
        bool Multiply = false) : EditItem(Page)
    {
        /// <summary>Evidenziatore: giallo trasparente che si "moltiplica" con il testo sotto (resta leggibile).</summary>
        public static ShapeItem Highlight(int page, PageRect box, Argb? color = null) =>
            new(page, box, Argb.Transparent, color ?? new Argb(0x80FFE14D), 0, Multiply: true);

        /// <summary>Bianchetto: copre quello che c'è sotto con un rettangolo pieno (di solito bianco).</summary>
        public static ShapeItem Whiteout(int page, PageRect box, Argb? color = null) =>
            new(page, box, Argb.Transparent, color ?? Argb.White, 0);
    }

    /// <summary>Linea o freccia.</summary>
    public sealed record LineItem(int Page, PagePoint From, PagePoint To, Argb Color, double Width, bool Arrow = false) : EditItem(Page);

    /// <summary>Tratti a mano libera (penna).</summary>
    public sealed record InkItem(int Page, IReadOnlyList<IReadOnlyList<PagePoint>> Strokes, Argb Color, double Width) : EditItem(Page);

    /// <summary>Immagine (PNG o JPEG) nel riquadro, senza deformarla.</summary>
    public sealed record ImageItem(int Page, PageRect Box, byte[] Data) : EditItem(Page);

    /// <summary>Firma disegnata, scritta o da immagine, nel riquadro.</summary>
    public sealed record SignatureItem(int Page, PageRect Box, HandSignature Signature) : EditItem(Page);

    /// <summary>
    /// Testo già nel PDF da cambiare: il blocco (<see cref="PdfTextBlock"/>) viene tolto e al suo posto si scrive il
    /// testo nuovo con un carattere simile.
    /// </summary>
    public sealed record TextReplacement(int Page, PdfTextBlock Block, string NewText) : EditItem(Page)
    {
        /// <summary>Spostamento del testo rispetto a dove si trovava, in punti.</summary>
        public double Dx { get; init; }
        public double Dy { get; init; }

        public bool IsMoved => Math.Abs(Dx) > 0.01 || Math.Abs(Dy) > 0.01;

        /// <summary>Il riquadro dove ora si trova il testo.</summary>
        public PageRect Box => Block.Box with { X = Block.Box.X + Dx, Y = Block.Box.Y + Dy };
    }

    /// <summary>Un'immagine già nella pagina (un oggetto immagine del contenuto), dove la si vede.</summary>
    public sealed record PdfPageImage(int Page, int Object, PageRect Box, int PixelWidth, int PixelHeight);

    /// <summary>
    /// Un'immagine già nella pagina spostata o ridimensionata (<see cref="Box"/>), sostituita con un'altra
    /// (<see cref="Replacement"/>, che entra nel riquadro senza deformarsi) oppure tolta.
    /// </summary>
    public sealed record ImageChange(int Page, PdfPageImage Image, PageRect Box, bool Deleted = false, byte[]? Replacement = null) : EditItem(Page)
    {
        public bool IsMoved => Math.Abs(Box.X - Image.Box.X) + Math.Abs(Box.Y - Image.Box.Y)
                               + Math.Abs(Box.Width - Image.Box.Width) + Math.Abs(Box.Height - Image.Box.Height) > 0.01;
    }

    /// <summary>
    /// Un link modificabile: riquadro e destinazione (indirizzo, oppure pagina del documento; -1 e nessun indirizzo
    /// per i link con altre azioni, che si possono solo spostare o togliere).
    /// </summary>
    public sealed record EditableLink(string Id, int Page, PageRect Box, string? Url, int TargetPage)
    {
        /// <summary>Posizione nell'elenco /Annots della pagina (-1 per i link nuovi).</summary>
        public int Source { get; init; } = -1;

        public bool HasTarget => Url != null || TargetPage >= 0;

        public static string NewId() => "dockpdf-link-" + Guid.NewGuid().ToString("N")[..12];

        public PdfLink ToLink() => new(Box, Url == null ? TargetPage : -1, Url);
    }

    /// <summary>
    /// Testo invisibile ma selezionabile e cercabile, allargato o stretto fino a occupare il riquadro: è il testo
    /// riconosciuto dall'OCR, messo sopra la parola nella scansione.
    /// </summary>
    public sealed record HiddenTextItem(int Page, PageRect Box, string Text) : EditItem(Page);

    /// <summary>
    /// Una firma fatta a mano: tratti (coordinate tra 0 e 1 rispetto a un riquadro <see cref="AspectRatio"/>:1),
    /// oppure un nome scritto in corsivo, oppure un'immagine PNG con lo sfondo trasparente.
    /// </summary>
    public sealed record HandSignature
    {
        public IReadOnlyList<IReadOnlyList<PagePoint>>? Strokes { get; init; }
        public string? TypedName { get; init; }
        public byte[]? Image { get; init; }
        public Argb Color { get; init; } = new(0xFF1B2A6B);

        /// <summary>Larghezza / altezza naturale della firma.</summary>
        public double AspectRatio { get; init; } = 3;

        /// <summary>Spessore del tratto rispetto all'altezza del riquadro.</summary>
        public double StrokeRatio { get; init; } = 0.035;

        /// <summary>Una sigla (le iniziali), conservata a parte rispetto alle firme.</summary>
        public bool Initials { get; init; }
    }

    /// <summary>
    /// Un pezzo di testo già presente nella pagina (di solito una riga): da dove viene, dove si trova e com'è scritto.
    /// </summary>
    public sealed record PdfTextBlock(int Page, IReadOnlyList<int> Objects, PageRect Box, string Text, double Size,
        FontFamilyKind Family, bool Bold, bool Italic, Argb Color, double Baseline);

    /// <summary>Tipi di campo dei moduli PDF.</summary>
    public enum FormFieldKind
    {
        Text,
        CheckBox,
        Choice,
        Radio,
        Other,
    }

    /// <summary>Un riquadro di un campo su una pagina.</summary>
    public sealed record FieldWidget(int Page, PageRect Box, string? OnState);

    /// <summary>Un campo di un modulo PDF compilabile.</summary>
    public sealed record FormField(string Name, FormFieldKind Kind, string Value, IReadOnlyList<string> Options,
        IReadOnlyList<FieldWidget> Widgets, bool ReadOnly, bool Multiline);

    /// <summary>I segni di Compila e firma: spunta, croce, punto e linea.</summary>
    public enum SymbolKind
    {
        Check,
        Cross,
        Dot,
        Line,
    }

    /// <summary>Un segno di Compila e firma, disegnato nel riquadro con il colore indicato.</summary>
    public sealed record SymbolItem(int Page, PageRect Box, SymbolKind Kind, Argb Color) : EditItem(Page);

    /// <summary>I tipi di campo che si possono creare preparando un modulo.</summary>
    public enum DesignFieldKind
    {
        Text,
        Date,
        CheckBox,
        Radio,
        ComboBox,
        ListBox,
        Button,
        Signature,
    }

    public enum FieldAlign
    {
        Left,
        Center,
        Right,
    }

    /// <summary>Il segno delle caselle e dei pulsanti d'opzione quando sono scelti.</summary>
    public enum CheckStyle
    {
        Check,
        Circle,
        Cross,
        Diamond,
        Square,
        Star,
    }

    /// <summary>Le proprietà di un campo del modulo (come la finestra Proprietà dei lettori di PDF).</summary>
    public sealed record FieldProps
    {
        public string Tooltip { get; init; } = "";
        public bool Required { get; init; }
        public bool ReadOnly { get; init; }
        public bool Multiline { get; init; }

        /// <summary>Numero massimo di caratteri (0 = nessun limite).</summary>
        public int MaxLength { get; init; }

        /// <summary>Le voci degli elenchi (a discesa e di scelta).</summary>
        public IReadOnlyList<string> Options { get; init; } = Array.Empty<string>();

        /// <summary>Il valore iniziale (quello che rimette "Reimposta il modulo").</summary>
        public string Default { get; init; } = "";

        /// <summary>Dimensione del testo in punti (0 = automatica).</summary>
        public double FontSize { get; init; }

        public FieldAlign Align { get; init; }
        public Argb Border { get; init; } = Argb.FromRgb(0x6B, 0x72, 0x80);
        public Argb Fill { get; init; } = Argb.Transparent;
        public Argb TextColor { get; init; } = Argb.FromRgb(0, 0, 0);
        public CheckStyle Check { get; init; }

        /// <summary>La scritta dei pulsanti.</summary>
        public string Caption { get; init; } = "";

        /// <summary>Il valore di una casella o di un pulsante d'opzione quando è scelto.</summary>
        public string Export { get; init; } = "Sì";

        /// <summary>Formato dei campi data (codici dei lettori di PDF: dd mm yyyy).</summary>
        public string DateFormat { get; init; } = "dd/mm/yyyy";

        /// <summary>Elenco a discesa in cui si può anche scrivere.</summary>
        public bool Editable { get; init; }

        /// <summary>Elenco di scelta con più voci scelte insieme.</summary>
        public bool MultiSelect { get; init; }

        public bool SameAs(FieldProps other) => this == other && Options.SequenceEqual(other.Options);
    }

    /// <summary>
    /// Un campo del modulo mentre si prepara: un riquadro su una pagina con nome, tipo e proprietà. I pulsanti
    /// d'opzione dello stesso gruppo hanno lo stesso nome (ognuno con il suo valore).
    /// </summary>
    public sealed record DesignField(string Id, string Name, DesignFieldKind Kind, int Page, PageRect Box, FieldProps Props)
    {
        /// <summary>Posizione nell'elenco /Annots della pagina (-1 per i campi nuovi).</summary>
        public int Source { get; init; } = -1;

        /// <summary>Per i campi firma: già firmato (non si sposta né si toglie).</summary>
        public bool Signed { get; init; }

        public static string NewId() => "dockpdf-field-" + Guid.NewGuid().ToString("N")[..12];
    }

    /// <summary>Tutte le modifiche di un salvataggio.</summary>
    public sealed class EditSet
    {
        public List<EditItem> Items { get; } = new();

        /// <summary>Il colore dei riquadri degli oscuramenti.</summary>
        public Argb RedactionFill { get; set; } = Argb.Black;

        /// <summary>Valori dei campi del modulo per nome completo; per le caselle "true"/"false", per i pulsanti d'opzione lo stato scelto.</summary>
        public Dictionary<string, string> Fields { get; } = new(StringComparer.Ordinal);

        /// <summary>I commenti letti dal file e quelli come sono ora (vedi <see cref="PdfComments"/>).</summary>
        public IReadOnlyList<PdfComment> OriginalComments { get; set; } = Array.Empty<PdfComment>();
        public IReadOnlyList<PdfComment> Comments { get; set; } = Array.Empty<PdfComment>();

        public bool CommentsChanged => !Comments.SequenceEqual(OriginalComments);

        /// <summary>I link letti dal file e quelli come sono ora (vedi <see cref="PdfLinks"/>).</summary>
        public IReadOnlyList<EditableLink> OriginalLinks { get; set; } = Array.Empty<EditableLink>();
        public IReadOnlyList<EditableLink> Links { get; set; } = Array.Empty<EditableLink>();

        public bool LinksChanged => !Links.SequenceEqual(OriginalLinks);

        /// <summary>I campi del modulo letti dal file e come sono ora nella preparazione del modulo (vedi <see cref="PdfFormDesign"/>).</summary>
        public IReadOnlyList<DesignField> OriginalDesign { get; set; } = Array.Empty<DesignField>();
        public IReadOnlyList<DesignField> Design { get; set; } = Array.Empty<DesignField>();

        public bool DesignChanged => !Design.SequenceEqual(OriginalDesign);

        public bool IsEmpty => Items.Count == 0 && Fields.Count == 0 && !CommentsChanged && !LinksChanged && !DesignChanged;
    }
}

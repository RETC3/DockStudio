using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;

namespace DockPDF.Engine
{
    /// <summary>I tipi di commento (annotazioni del PDF) che DockPDF sa leggere, disegnare e scrivere.</summary>
    public enum CommentKind
    {
        /// <summary>Nota adesiva: un'icona sulla pagina con il testo nel pannello.</summary>
        Note,

        /// <summary>Casella di testo scritta sulla pagina.</summary>
        FreeText,

        Highlight,
        Underline,
        StrikeOut,
        Squiggly,

        /// <summary>Disegno a mano libera.</summary>
        Ink,

        Line,
        Arrow,
        Square,
        Circle,

        /// <summary>Timbro con una scritta (Approvato, Bozza…).</summary>
        Stamp,
    }

    /// <summary>Lo stato di revisione di un commento.</summary>
    public enum CommentStatus
    {
        None,
        Accepted,
        Rejected,
        Cancelled,
        Completed,
    }

    /// <summary>Una risposta a un commento.</summary>
    public sealed record CommentReply(string Id, string Author, DateTime? Date, string Text)
    {
        /// <summary>Posizione nell'elenco /Annots della pagina, se la risposta viene dal file.</summary>
        public int Source { get; init; } = -1;
    }

    /// <summary>
    /// Un commento: le coordinate sono "come si vede la pagina" (punti, origine in alto a sinistra), come per le
    /// modifiche. <see cref="Box"/> è il riquadro occupato; i segni sul testo hanno anche i riquadri delle righe,
    /// i disegni i tratti, linee e frecce gli estremi.
    /// </summary>
    public sealed record PdfComment
    {
        public required string Id { get; init; }
        public int Page { get; init; }
        public CommentKind Kind { get; init; }
        public PageRect Box { get; init; }
        public string Text { get; init; } = "";
        public string Author { get; init; } = "";
        public DateTime? Date { get; init; }
        public Argb Color { get; init; } = new(0xFFFFD54F);
        public double Width { get; init; } = 1.5;
        public double FontSize { get; init; } = 12;
        public IReadOnlyList<PageRect> Quads { get; init; } = Array.Empty<PageRect>();
        public IReadOnlyList<IReadOnlyList<PagePoint>> Ink { get; init; } = Array.Empty<IReadOnlyList<PagePoint>>();
        public PagePoint From { get; init; }
        public PagePoint To { get; init; }

        /// <summary>Nome del timbro (/Name del PDF: Approved, Draft…) e la scritta che mostra.</summary>
        public string StampName { get; init; } = "";
        public string StampLabel { get; init; } = "";

        public IReadOnlyList<CommentReply> Replies { get; init; } = Array.Empty<CommentReply>();
        public CommentStatus Status { get; init; }

        /// <summary>Posizione nell'elenco /Annots della pagina, se il commento viene dal file (-1 se è nuovo).</summary>
        public int Source { get; init; } = -1;

        /// <summary>I segni sul testo seguono il testo: non si spostano.</summary>
        public bool IsTextMarkup => Kind is CommentKind.Highlight or CommentKind.Underline or CommentKind.StrikeOut or CommentKind.Squiggly;

        /// <summary>Si possono allargare o stringere trascinando l'angolo.</summary>
        public bool CanResize => Kind is CommentKind.FreeText or CommentKind.Square or CommentKind.Circle or CommentKind.Stamp;

        public static string NewId() => "dockpdf-" + Guid.NewGuid().ToString("N");

        /// <summary>Lo stesso commento spostato di (dx, dy) punti.</summary>
        public PdfComment Moved(double dx, double dy)
        {
            PageRect M(PageRect r) => r with { X = r.X + dx, Y = r.Y + dy };
            PagePoint P(PagePoint p) => new(p.X + dx, p.Y + dy);
            return this with
            {
                Box = M(Box),
                Quads = Quads.Select(M).ToList(),
                Ink = Ink.Select(s => (IReadOnlyList<PagePoint>)s.Select(P).ToList()).ToList(),
                From = P(From),
                To = P(To),
            };
        }

        /// <summary>Riquadro dei tratti, delle righe o della linea (con un margine per lo spessore).</summary>
        public static PageRect BoundsOf(IEnumerable<PagePoint> points, double pad)
        {
            var list = points.ToList();
            if (list.Count == 0) return default;
            double x1 = list.Min(p => p.X), y1 = list.Min(p => p.Y), x2 = list.Max(p => p.X), y2 = list.Max(p => p.Y);
            return new PageRect(x1 - pad, y1 - pad, x2 - x1 + 2 * pad, y2 - y1 + 2 * pad);
        }

        public static PageRect Union(IReadOnlyList<PageRect> rects)
        {
            if (rects.Count == 0) return default;
            double x1 = rects.Min(r => r.X), y1 = rects.Min(r => r.Y), x2 = rects.Max(r => r.Right), y2 = rects.Max(r => r.Bottom);
            return new PageRect(x1, y1, x2 - x1, y2 - y1);
        }

        /// <summary>
        /// True se i due commenti si vedono uguali sulla pagina (cambiano solo testo, risposte o stato, che non si
        /// vedono; per le caselle di testo invece il testo si vede).
        /// </summary>
        public static bool SameLook(PdfComment a, PdfComment b) =>
            a.Kind == b.Kind && a.Page == b.Page && Near(a.Box, b.Box) && a.Color == b.Color && a.Width.Equals(b.Width)
            && a.FontSize.Equals(b.FontSize) && Near(a.From, b.From) && Near(a.To, b.To) && a.StampLabel == b.StampLabel
            && (ReferenceEquals(a.Quads, b.Quads) || a.Quads.Count == b.Quads.Count && a.Quads.Zip(b.Quads).All(p => Near(p.First, p.Second)))
            && (ReferenceEquals(a.Ink, b.Ink) || a.Ink.Count == b.Ink.Count && a.Ink.Zip(b.Ink).All(p => p.First.Count == p.Second.Count
                   && p.First.Zip(p.Second).All(q => Math.Abs(q.First.X - q.Second.X) < 1e-6 && Math.Abs(q.First.Y - q.Second.Y) < 1e-6)))
            && (a.Kind != CommentKind.FreeText || a.Text == b.Text);

        private static bool Near(PagePoint a, PagePoint b) => Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6;

        private static bool Near(PageRect a, PageRect b) =>
            Math.Abs(a.X - b.X) < 1e-6 && Math.Abs(a.Y - b.Y) < 1e-6 && Math.Abs(a.Width - b.Width) < 1e-6 && Math.Abs(a.Height - b.Height) < 1e-6;
    }

    /// <summary>
    /// Lettura e scrittura dei commenti come annotazioni vere del PDF (con il loro aspetto disegnato), così si
    /// vedono e si modificano anche negli altri lettori. Le annotazioni che non cambiano restano come sono.
    /// </summary>
    public static class PdfComments
    {
        private const int FlagHidden = 2;
        private const int FlagPrint = 4;

        private static readonly Dictionary<string, CommentKind> Subtypes = new()
        {
            ["/Text"] = CommentKind.Note,
            ["/FreeText"] = CommentKind.FreeText,
            ["/Highlight"] = CommentKind.Highlight,
            ["/Underline"] = CommentKind.Underline,
            ["/StrikeOut"] = CommentKind.StrikeOut,
            ["/Squiggly"] = CommentKind.Squiggly,
            ["/Ink"] = CommentKind.Ink,
            ["/Line"] = CommentKind.Line,
            ["/Square"] = CommentKind.Square,
            ["/Circle"] = CommentKind.Circle,
            ["/Stamp"] = CommentKind.Stamp,
        };

        private static string Subtype(CommentKind kind) => kind switch
        {
            CommentKind.Arrow => "/Line",
            _ => Subtypes.First(p => p.Value == kind).Key,
        };

        // ---- Lettura -----------------------------------------------------------------------------------

        /// <summary>I commenti del PDF, pagina per pagina, con risposte e stato.</summary>
        public static IReadOnlyList<PdfComment> Read(string path, string? password, PdfFile view)
        {
            using var document = PdfForms.OpenForRead(path, password);
            var geometry = Enumerable.Range(0, Math.Min(view.PageCount, document.PageCount)).Select(view.Geometry).ToList();
            return Read(document, geometry);
        }

        public static IReadOnlyList<PdfComment> Read(byte[] bytes, PdfFile view)
        {
            using var document = PdfSharp.Pdf.IO.PdfReader.Open(new System.IO.MemoryStream(bytes), PdfSharp.Pdf.IO.PdfDocumentOpenMode.Modify);
            var geometry = Enumerable.Range(0, Math.Min(view.PageCount, document.PageCount)).Select(view.Geometry).ToList();
            return Read(document, geometry);
        }

        public static IReadOnlyList<PdfComment> Read(PdfDocument document, IReadOnlyList<PageGeometry> geometry)
        {
            var comments = new List<PdfComment>();
            var ids = new HashSet<string>();
            var byDict = new Dictionary<PdfDictionary, int>(ReferenceEqualityComparer.Instance);
            var replies = new List<(PdfDictionary Dict, PdfDictionary Parent, int Page, int Index)>();

            for (int p = 0; p < geometry.Count; p++)
            {
                if (Resolve(document.Pages[p].Elements["/Annots"]) is not PdfArray annots) continue;
                var g = geometry[p];
                for (int i = 0; i < annots.Elements.Count; i++)
                {
                    if (Resolve(annots.Elements[i]) is not PdfDictionary dict) continue;
                    if (Resolve(dict.Elements["/IRT"]) is PdfDictionary parent)
                    {
                        replies.Add((dict, parent, p, i));
                        continue;
                    }
                    var comment = ReadOne(dict, p, i, g);
                    if (comment == null) continue;
                    if (!ids.Add(comment.Id)) comment = comment with { Id = PdfComment.NewId() }; // /NM ripetuti
                    ids.Add(comment.Id);
                    byDict[dict] = comments.Count;
                    comments.Add(comment);
                }
            }

            // risposte e stati, in ordine di data
            foreach (var (dict, parent, _, index) in replies.OrderBy(r => DateOf(r.Dict) ?? DateTime.MinValue))
            {
                if (!byDict.TryGetValue(parent, out int at)) continue;
                var c = comments[at];
                string rt = Name(dict, "/RT") ?? "/R";
                if (rt != "/R") continue;
                var model = Text(dict, "/StateModel").TrimStart('/');
                var state = Text(dict, "/State").TrimStart('/');
                if (state.Length > 0 && model is "" or "Review")
                {
                    comments[at] = c with { Status = state switch
                    {
                        "Accepted" => CommentStatus.Accepted,
                        "Rejected" => CommentStatus.Rejected,
                        "Cancelled" => CommentStatus.Cancelled,
                        "Completed" => CommentStatus.Completed,
                        _ => CommentStatus.None,
                    } };
                    continue;
                }
                if (model.Length > 0 || state.Length > 0) continue; // segni di spunta e altri stati privati
                var reply = new CommentReply(Text(dict, "/NM") is { Length: > 0 } nm ? nm : PdfComment.NewId(), Text(dict, "/T"), DateOf(dict), Text(dict, "/Contents")) { Source = index };
                comments[at] = c with { Replies = c.Replies.Append(reply).ToList() };
            }
            return comments;
        }

        private static PdfComment? ReadOne(PdfDictionary dict, int page, int index, PageGeometry g)
        {
            var subtype = Name(dict, "/Subtype");
            if (subtype == null || !Subtypes.TryGetValue(subtype, out var kind)) return null;
            int flags = Int(dict, "/F");
            if ((flags & FlagHidden) != 0) return null;
            var rect = Numbers(dict, "/Rect");
            if (rect.Count != 4) return null;
            var box = g.ToView(Math.Min(rect[0], rect[2]), Math.Min(rect[1], rect[3]), Math.Max(rect[0], rect[2]), Math.Max(rect[1], rect[3]));

            var comment = new PdfComment
            {
                Id = Text(dict, "/NM") is { Length: > 0 } nm ? nm : PdfComment.NewId(),
                Page = page,
                Kind = kind,
                Box = box,
                Text = Text(dict, "/Contents"),
                Author = Text(dict, "/T"),
                Date = DateOf(dict),
                Color = ColorOf(dict, kind),
                Width = BorderWidth(dict),
                Source = index,
            };

            switch (kind)
            {
                case CommentKind.FreeText:
                {
                    var (size, color) = ParseDa(Text(dict, "/DA"));
                    comment = comment with { FontSize = size, Color = color };
                    break;
                }
                case CommentKind.Highlight or CommentKind.Underline or CommentKind.StrikeOut or CommentKind.Squiggly:
                {
                    var q = Numbers(dict, "/QuadPoints");
                    var quads = new List<PageRect>();
                    for (int i = 0; i + 7 < q.Count; i += 8)
                    {
                        var points = Enumerable.Range(0, 4).Select(k => g.ToView(q[i + 2 * k], q[i + 2 * k + 1])).ToList();
                        quads.Add(PdfComment.BoundsOf(points, 0));
                    }
                    if (quads.Count == 0) quads.Add(box);
                    comment = comment with { Quads = quads };
                    break;
                }
                case CommentKind.Ink:
                {
                    var strokes = new List<IReadOnlyList<PagePoint>>();
                    if (Resolve(dict.Elements["/InkList"]) is PdfArray list)
                        foreach (var item in list.Elements)
                        {
                            if (Resolve(item) is not PdfArray stroke) continue;
                            var n = stroke.Elements.Select(e => Number(Resolve(e))).ToList();
                            var points = new List<PagePoint>();
                            for (int i = 0; i + 1 < n.Count; i += 2) points.Add(g.ToView(n[i], n[i + 1]));
                            if (points.Count > 0) strokes.Add(points);
                        }
                    comment = comment with { Ink = strokes };
                    break;
                }
                case CommentKind.Line:
                {
                    var l = Numbers(dict, "/L");
                    if (l.Count == 4) comment = comment with { From = g.ToView(l[0], l[1]), To = g.ToView(l[2], l[3]) };
                    if (Resolve(dict.Elements["/LE"]) is PdfArray le && le.Elements.Count == 2 && Resolve(le.Elements[1]) is PdfName end && end.Value is not "/None")
                        comment = comment with { Kind = CommentKind.Arrow };
                    break;
                }
                case CommentKind.Stamp:
                {
                    var name = (Name(dict, "/Name") ?? "/Draft").TrimStart('/');
                    var subject = Text(dict, "/Subj");
                    comment = comment with { StampName = name, StampLabel = subject.Length > 0 && subject != "Stamp" ? subject : name };
                    break;
                }
            }
            return comment;
        }

        // ---- Scrittura ---------------------------------------------------------------------------------

        /// <summary>
        /// Porta nel documento i commenti come sono ora: toglie quelli eliminati (con le risposte), aggiorna quelli
        /// cambiati e aggiunge i nuovi. <paramref name="original"/> sono i commenti letti dal file.
        /// </summary>
        public static void Apply(PdfDocument document, IReadOnlyList<PageGeometry> geometry,
            IReadOnlyList<PdfComment> original, IReadOnlyList<PdfComment> current)
        {
            PdfFonts.Install();
            var now = DateTime.Now;
            var currentById = current.ToDictionary(c => c.Id);

            // prima si trovano i dizionari (gli indici valgono finché non si tocca niente)
            PdfDictionary? Find(int page, int index)
            {
                if (index < 0 || page >= document.PageCount) return null;
                return Resolve(document.Pages[page].Elements["/Annots"]) is PdfArray a && index < a.Elements.Count
                    ? Resolve(a.Elements[index]) as PdfDictionary
                    : null;
            }
            var originalDicts = new Dictionary<string, PdfDictionary>();
            var replyDicts = new Dictionary<string, PdfDictionary>();
            foreach (var o in original)
            {
                if (Find(o.Page, o.Source) is { } d && Subtypes.ContainsKey(Name(d, "/Subtype") ?? "")) originalDicts[o.Id] = d;
                foreach (var r in o.Replies)
                    if (Find(o.Page, r.Source) is { } rd) replyDicts[r.Id] = rd;
            }

            var remove = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
            foreach (var o in original)
            {
                if (!originalDicts.TryGetValue(o.Id, out var dict)) continue;
                if (!currentById.TryGetValue(o.Id, out var c))
                {
                    remove.Add(dict);
                    continue;
                }
                if (Equals(o, c)) continue;
                var g = geometry[c.Page];
                if (!PdfComment.SameLook(o, c))
                {
                    double dx = c.Box.X - o.Box.X, dy = c.Box.Y - o.Box.Y;
                    if (PdfComment.SameLook(o.Moved(dx, dy), c)) Translate(dict, g, dx, dy);
                    else Write(document, dict, g, c);
                }
                if (o.Text != c.Text) dict.Elements["/Contents"] = Str(c.Text);
                dict.Elements["/M"] = new PdfString(PdfDate(now));

                // risposte tolte, cambiate, nuove
                var keep = c.Replies.ToDictionary(r => r.Id);
                foreach (var r in o.Replies)
                {
                    if (!replyDicts.TryGetValue(r.Id, out var rd)) continue;
                    if (!keep.TryGetValue(r.Id, out var now2)) remove.Add(rd);
                    else if (now2.Text != r.Text)
                    {
                        rd.Elements["/Contents"] = Str(now2.Text);
                        rd.Elements["/M"] = new PdfString(PdfDate(now));
                    }
                }
                var page = document.Pages[c.Page];
                foreach (var r in c.Replies.Where(r => r.Source < 0)) AddReply(document, page, dict, g, c, r, now);
                if (o.Status != c.Status) AddStatus(document, page, dict, g, c, now);
            }

            // le risposte e i fumetti dei commenti tolti se ne vanno con loro
            if (remove.Count > 0)
            {
                bool more = true;
                while (more)
                {
                    more = false;
                    for (int p = 0; p < document.PageCount; p++)
                    {
                        if (Resolve(document.Pages[p].Elements["/Annots"]) is not PdfArray annots) continue;
                        foreach (var item in annots.Elements.ToList())
                        {
                            if (Resolve(item) is not PdfDictionary d || remove.Contains(d)) continue;
                            if ((Resolve(d.Elements["/IRT"]) is PdfDictionary irt && remove.Contains(irt))
                                || (Resolve(d.Elements["/Parent"]) is PdfDictionary parent && remove.Contains(parent) && Name(d, "/Subtype") == "/Popup"))
                                more |= remove.Add(d);
                        }
                    }
                }
                for (int p = 0; p < document.PageCount; p++)
                {
                    if (Resolve(document.Pages[p].Elements["/Annots"]) is not PdfArray annots) continue;
                    for (int i = annots.Elements.Count - 1; i >= 0; i--)
                        if (Resolve(annots.Elements[i]) is PdfDictionary d && remove.Contains(d)) annots.Elements.RemoveAt(i);
                }
            }

            // i nuovi
            var originalIds = original.Select(o => o.Id).ToHashSet();
            foreach (var c in current.Where(c => !originalIds.Contains(c.Id) || !originalDicts.ContainsKey(c.Id)))
            {
                if (c.Page < 0 || c.Page >= document.PageCount) continue;
                var page = document.Pages[c.Page];
                var g = geometry[c.Page];
                var dict = NewAnnotation(document, page, Subtype(c.Kind));
                dict.Elements["/NM"] = Str(c.Id);
                dict.Elements["/T"] = Str(c.Author);
                dict.Elements["/Contents"] = Str(c.Text);
                dict.Elements["/CreationDate"] = new PdfString(PdfDate(c.Date ?? now));
                dict.Elements["/M"] = new PdfString(PdfDate(c.Date ?? now));
                dict.Elements["/F"] = new PdfInteger(FlagPrint);
                Write(document, dict, g, c);
                foreach (var r in c.Replies) AddReply(document, page, dict, g, c, r, now);
                if (c.Status != CommentStatus.None) AddStatus(document, page, dict, g, c, now);
            }
        }

        private static PdfDictionary NewAnnotation(PdfDocument document, PdfPage page, string subtype)
        {
            var dict = new PdfDictionary(document);
            document.Internals.AddObject(dict);
            dict.Elements["/Type"] = new PdfName("/Annot");
            dict.Elements["/Subtype"] = new PdfName(subtype);
            dict.Elements["/P"] = page.Reference;
            if (Resolve(page.Elements["/Annots"]) is not PdfArray annots)
            {
                annots = new PdfArray(document);
                page.Elements["/Annots"] = annots;
            }
            annots.Elements.Add(dict.Reference!);
            return dict;
        }

        private static void AddReply(PdfDocument document, PdfPage page, PdfDictionary parent, PageGeometry g, PdfComment c, CommentReply r, DateTime now)
        {
            var dict = ReplyBase(document, page, parent, g, c, r.Date ?? now);
            dict.Elements["/NM"] = Str(r.Id);
            dict.Elements["/T"] = Str(r.Author);
            dict.Elements["/Contents"] = Str(r.Text);
        }

        private static void AddStatus(PdfDocument document, PdfPage page, PdfDictionary parent, PageGeometry g, PdfComment c, DateTime now)
        {
            var dict = ReplyBase(document, page, parent, g, c, now);
            dict.Elements["/NM"] = Str(PdfComment.NewId());
            dict.Elements["/T"] = Str(c.Author);
            dict.Elements["/State"] = Str(c.Status.ToString());
            dict.Elements["/StateModel"] = Str("Review");
            dict.Elements["/Contents"] = Str(c.Status.ToString());
        }

        /// <summary>Le risposte sono note collegate al commento (/IRT), senza niente da disegnare.</summary>
        private static PdfDictionary ReplyBase(PdfDocument document, PdfPage page, PdfDictionary parent, PageGeometry g, PdfComment c, DateTime date)
        {
            var dict = NewAnnotation(document, page, "/Text");
            dict.Elements["/IRT"] = parent.Reference!;
            dict.Elements["/RT"] = new PdfName("/R");
            var at = g.FromView(c.Box.X, c.Box.Y);
            dict.Elements["/Rect"] = new PdfArray(document, new PdfReal(at.X), new PdfReal(at.Y - 20), new PdfReal(at.X + 20), new PdfReal(at.Y));
            dict.Elements["/F"] = new PdfInteger(FlagPrint | 8 | 16);
            dict.Elements["/M"] = new PdfString(PdfDate(date));
            dict.Elements["/CreationDate"] = new PdfString(PdfDate(date));
            dict.Elements["/AP"] = Appearance(document, new XRect(at.X, at.Y - 20, 0, 0), "", null);
            return dict;
        }

        /// <summary>Solo spostato: si spostano riquadro e punti, l'aspetto disegnato resta lo stesso.</summary>
        private static void Translate(PdfDictionary dict, PageGeometry g, double dx, double dy)
        {
            var o = g.FromView(0, 0);
            var d = g.FromView(dx, dy);
            double px = d.X - o.X, py = d.Y - o.Y;
            foreach (var key in new[] { "/Rect", "/QuadPoints", "/InkList", "/L", "/Vertices" })
            {
                switch (Resolve(dict.Elements[key]))
                {
                    case PdfArray a when key == "/InkList":
                        foreach (var s in a.Elements) if (Resolve(s) is PdfArray stroke) Shift(stroke, px, py);
                        break;
                    case PdfArray a:
                        Shift(a, px, py);
                        break;
                }
            }
            // il fumetto (popup) segue
            if (Resolve(dict.Elements["/Popup"]) is PdfDictionary popup && Resolve(popup.Elements["/Rect"]) is PdfArray pr) Shift(pr, px, py);
        }

        private static void Shift(PdfArray a, double dx, double dy)
        {
            for (int i = 0; i < a.Elements.Count; i++)
                a.Elements[i] = new PdfReal(Number(Resolve(a.Elements[i])) + (i % 2 == 0 ? dx : dy));
        }

        /// <summary>Scrive nel dizionario forma, colore e aspetto del commento.</summary>
        private static void Write(PdfDocument document, PdfDictionary dict, PageGeometry g, PdfComment c)
        {
            double pad = c.Kind switch
            {
                CommentKind.Ink or CommentKind.Line or CommentKind.Arrow => Math.Max(3, c.Width * 2) + (c.Kind == CommentKind.Arrow ? Math.Max(6, c.Width * 4) : 0),
                CommentKind.Squiggly or CommentKind.Underline => 2,
                _ => 0,
            };
            var view = c.Kind switch
            {
                CommentKind.Ink => PdfComment.BoundsOf(c.Ink.SelectMany(s => s), pad),
                CommentKind.Line or CommentKind.Arrow => PdfComment.BoundsOf(new[] { c.From, c.To }, pad),
                _ when c.IsTextMarkup && c.Quads.Count > 0 => Inflate(PdfComment.Union(c.Quads), pad),
                _ => Inflate(c.Box, pad),
            };
            var a = g.FromView(view.X, view.Y);
            var b = g.FromView(view.Right, view.Bottom);
            var rect = new XRect(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(b.X - a.X), Math.Abs(b.Y - a.Y));
            dict.Elements["/Rect"] = new PdfArray(document, new PdfReal(rect.Left), new PdfReal(rect.Top), new PdfReal(rect.Right), new PdfReal(rect.Bottom));
            dict.Elements.Remove("/Popup");

            var color = c.Color;
            if (c.Kind == CommentKind.FreeText)
            {
                dict.Elements["/DA"] = new PdfString(FormattableString.Invariant($"/Helv {c.FontSize:0.##} Tf {color.R / 255.0:0.###} {color.G / 255.0:0.###} {color.B / 255.0:0.###} rg"));
                dict.Elements["/Q"] = new PdfInteger(0);
                dict.Elements.Remove("/C");
                dict.Elements["/BS"] = Border(document, 0);
            }
            else
            {
                dict.Elements["/C"] = new PdfArray(document, new PdfReal(color.R / 255.0), new PdfReal(color.G / 255.0), new PdfReal(color.B / 255.0));
                if (c.Kind is CommentKind.Ink or CommentKind.Line or CommentKind.Arrow or CommentKind.Square or CommentKind.Circle)
                    dict.Elements["/BS"] = Border(document, c.Width);
            }
            if (color.A < 255) dict.Elements["/CA"] = new PdfReal(Math.Round(color.A / 255.0, 3));
            else dict.Elements.Remove("/CA");

            switch (c.Kind)
            {
                case CommentKind.Note:
                    dict.Elements["/Name"] = new PdfName("/Comment");
                    dict.Elements["/Open"] = new PdfBoolean(false);
                    break;
                case CommentKind.Highlight or CommentKind.Underline or CommentKind.StrikeOut or CommentKind.Squiggly:
                {
                    var q = new PdfArray(document);
                    foreach (var r in c.Quads)
                        foreach (var p in new[] { new PagePoint(r.X, r.Y), new PagePoint(r.Right, r.Y), new PagePoint(r.X, r.Bottom), new PagePoint(r.Right, r.Bottom) })
                        {
                            var pp = g.FromView(p.X, p.Y);
                            q.Elements.Add(new PdfReal(pp.X));
                            q.Elements.Add(new PdfReal(pp.Y));
                        }
                    dict.Elements["/QuadPoints"] = q;
                    break;
                }
                case CommentKind.Ink:
                {
                    var list = new PdfArray(document);
                    foreach (var s in c.Ink)
                    {
                        var stroke = new PdfArray(document);
                        foreach (var p in s)
                        {
                            var pp = g.FromView(p.X, p.Y);
                            stroke.Elements.Add(new PdfReal(pp.X));
                            stroke.Elements.Add(new PdfReal(pp.Y));
                        }
                        list.Elements.Add(stroke);
                    }
                    dict.Elements["/InkList"] = list;
                    break;
                }
                case CommentKind.Line or CommentKind.Arrow:
                {
                    var f = g.FromView(c.From.X, c.From.Y);
                    var t = g.FromView(c.To.X, c.To.Y);
                    dict.Elements["/L"] = new PdfArray(document, new PdfReal(f.X), new PdfReal(f.Y), new PdfReal(t.X), new PdfReal(t.Y));
                    dict.Elements["/LE"] = new PdfArray(document, new PdfName("/None"), new PdfName(c.Kind == CommentKind.Arrow ? "/ClosedArrow" : "/None"));
                    break;
                }
                case CommentKind.Stamp:
                    dict.Elements["/Name"] = new PdfName("/" + (c.StampName.Length > 0 ? c.StampName : "Draft"));
                    dict.Elements["/Subj"] = Str(c.StampLabel);
                    break;
            }

            var content = new Content(g);
            Draw(content, c);
            dict.Elements["/AP"] = Appearance(document, rect, content.ToString(), content.NeedsMultiply ? "multiply" : null, c.Color.A);
        }

        private static PageRect Inflate(PageRect r, double d) => new(r.X - d, r.Y - d, r.Width + 2 * d, r.Height + 2 * d);

        private static PdfDictionary Border(PdfDocument document, double width)
        {
            var bs = new PdfDictionary(document);
            bs.Elements["/W"] = new PdfReal(width);
            bs.Elements["/S"] = new PdfName("/S");
            return bs;
        }

        /// <summary>Il dizionario /AP con l'aspetto normale: un form XObject grande come il riquadro.</summary>
        private static PdfDictionary Appearance(PdfDocument document, XRect rect, string content, string? blend, byte alpha = 255)
        {
            var form = new PdfDictionary(document);
            form.Elements["/Type"] = new PdfName("/XObject");
            form.Elements["/Subtype"] = new PdfName("/Form");
            form.Elements["/BBox"] = new PdfArray(document, new PdfReal(rect.Left), new PdfReal(rect.Top), new PdfReal(rect.Right), new PdfReal(rect.Bottom));
            var resources = new PdfDictionary(document);
            var fonts = new PdfDictionary(document);
            foreach (var (key, name) in new[] { ("/Helv", "/Helvetica"), ("/HeBo", "/Helvetica-Bold") })
            {
                var font = new PdfDictionary(document);
                font.Elements["/Type"] = new PdfName("/Font");
                font.Elements["/Subtype"] = new PdfName("/Type1");
                font.Elements["/BaseFont"] = new PdfName(name);
                font.Elements["/Encoding"] = new PdfName("/WinAnsiEncoding");
                fonts.Elements[key] = font;
            }
            resources.Elements["/Font"] = fonts;
            var gs = new PdfDictionary(document);
            gs.Elements["/Type"] = new PdfName("/ExtGState");
            gs.Elements["/CA"] = new PdfReal(Math.Round(alpha / 255.0, 3));
            gs.Elements["/ca"] = new PdfReal(Math.Round(alpha / 255.0, 3));
            if (blend == "multiply") gs.Elements["/BM"] = new PdfName("/Multiply");
            var states = new PdfDictionary(document);
            states.Elements["/GS0"] = gs;
            resources.Elements["/ExtGState"] = states;
            form.Elements["/Resources"] = resources;
            form.CreateStream(Encoding.ASCII.GetBytes(content));
            document.Internals.AddObject(form);
            var ap = new PdfDictionary(document);
            ap.Elements["/N"] = form.Reference!;
            return ap;
        }

        // ---- Disegno dell'aspetto -----------------------------------------------------------------------

        /// <summary>
        /// Operatori PDF scritti "come si vede la pagina": all'inizio una matrice porta dalla vista alla pagina,
        /// così il disegno è dritto anche sulle pagine girate.
        /// </summary>
        private sealed class Content
        {
            private readonly StringBuilder _s = new();

            public Content(PageGeometry g)
            {
                var o = g.FromView(0, 0);
                var x = g.FromView(1, 0);
                var y = g.FromView(0, 1);
                Op($"q /GS0 gs {N(x.X - o.X)} {N(x.Y - o.Y)} {N(y.X - o.X)} {N(y.Y - o.Y)} {N(o.X)} {N(o.Y)} cm");
            }

            public bool NeedsMultiply { get; set; }

            public void Op(string s) => _s.Append(s).Append('\n');

            public static string N(double v) => Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture);

            public void Stroke(Argb c) => Op($"{N(c.R / 255.0)} {N(c.G / 255.0)} {N(c.B / 255.0)} RG");

            public void Fill(Argb c) => Op($"{N(c.R / 255.0)} {N(c.G / 255.0)} {N(c.B / 255.0)} rg");

            /// <summary>Testo con l'alto a sinistra in (x, y): la matrice del testo lo raddrizza (la vista va verso il basso).</summary>
            public void Text(string font, double size, double x, double baseline, string text) =>
                Op($"BT /{font} {N(size)} Tf 1 0 0 -1 {N(x)} {N(baseline)} Tm {Literal(text)} Tj ET");

            public override string ToString() => _s + "Q\n";
        }

        private static void Draw(Content p, PdfComment c)
        {
            var color = c.Color;
            switch (c.Kind)
            {
                case CommentKind.Note:
                {
                    // fumetto con tre righe, grande come il riquadro (pensato su 20×20)
                    double s = c.Box.Width / 20, x = c.Box.X, y = c.Box.Y;
                    string P(double px, double py) => $"{Content.N(x + px * s)} {Content.N(y + py * s)}";
                    p.Fill(color);
                    p.Op("0.25 0.25 0.25 RG " + Content.N(0.8 * s) + " w 1 j");
                    p.Op($"{P(2, 2)} m {P(18, 2)} l {P(18, 14)} l {P(10, 14)} l {P(5, 18.5)} l {P(6, 14)} l {P(2, 14)} l h B");
                    p.Op($"{P(5, 5.5)} m {P(15, 5.5)} l {P(5, 8)} m {P(15, 8)} l {P(5, 10.5)} m {P(12, 10.5)} l S");
                    break;
                }
                case CommentKind.FreeText:
                {
                    p.Fill(color);
                    double y = c.Box.Y + 2 + c.FontSize * 0.905;
                    foreach (var line in WrapText(c.Text, c.FontSize, c.Box.Width - 4, false))
                    {
                        p.Text("Helv", c.FontSize, c.Box.X + 2, y, line);
                        y += c.FontSize * 1.2;
                    }
                    break;
                }
                case CommentKind.Highlight:
                    p.NeedsMultiply = true;
                    p.Fill(color);
                    foreach (var q in c.Quads) p.Op($"{Content.N(q.X)} {Content.N(q.Y)} {Content.N(q.Width)} {Content.N(q.Height)} re f");
                    break;
                case CommentKind.Underline or CommentKind.StrikeOut:
                    p.Stroke(color);
                    foreach (var q in c.Quads)
                    {
                        double w = Math.Max(0.6, q.Height / 14);
                        double y = c.Kind == CommentKind.Underline ? q.Bottom - w : q.Y + q.Height * 0.55;
                        p.Op($"{Content.N(w)} w {Content.N(q.X)} {Content.N(y)} m {Content.N(q.Right)} {Content.N(y)} l S");
                    }
                    break;
                case CommentKind.Squiggly:
                    p.Stroke(color);
                    foreach (var q in c.Quads)
                    {
                        double w = Math.Max(0.6, q.Height / 16), step = Math.Max(2, q.Height / 6), amp = step / 2;
                        double y = q.Bottom - amp;
                        var sb = new StringBuilder($"{Content.N(w)} w 1 j {Content.N(q.X)} {Content.N(y)} m");
                        int k = 1;
                        for (double x = q.X + step; x <= q.Right + 0.01; x += step, k++)
                            sb.Append($" {Content.N(x)} {Content.N(y + (k % 2 == 1 ? amp : 0))} l");
                        p.Op(sb + " S");
                    }
                    break;
                case CommentKind.Ink:
                    p.Stroke(color);
                    p.Op($"{Content.N(c.Width)} w 1 J 1 j");
                    foreach (var s in c.Ink)
                    {
                        if (s.Count == 0) continue;
                        var sb = new StringBuilder($"{Content.N(s[0].X)} {Content.N(s[0].Y)} m");
                        if (s.Count == 1) sb.Append($" {Content.N(s[0].X + 0.01)} {Content.N(s[0].Y)} l");
                        foreach (var pt in s.Skip(1)) sb.Append($" {Content.N(pt.X)} {Content.N(pt.Y)} l");
                        p.Op(sb + " S");
                    }
                    break;
                case CommentKind.Line or CommentKind.Arrow:
                {
                    p.Stroke(color);
                    p.Fill(color);
                    p.Op($"{Content.N(c.Width)} w 1 J 1 j {Content.N(c.From.X)} {Content.N(c.From.Y)} m {Content.N(c.To.X)} {Content.N(c.To.Y)} l S");
                    if (c.Kind == CommentKind.Arrow && ArrowHead(c.From, c.To, c.Width) is { } head)
                        p.Op($"{Content.N(c.To.X)} {Content.N(c.To.Y)} m {Content.N(head.A.X)} {Content.N(head.A.Y)} l {Content.N(head.B.X)} {Content.N(head.B.Y)} l h f");
                    break;
                }
                case CommentKind.Square:
                {
                    var r = Inflate(c.Box, -c.Width / 2);
                    p.Stroke(color);
                    p.Op($"{Content.N(c.Width)} w 1 j {Content.N(r.X)} {Content.N(r.Y)} {Content.N(r.Width)} {Content.N(r.Height)} re S");
                    break;
                }
                case CommentKind.Circle:
                {
                    var r = Inflate(c.Box, -c.Width / 2);
                    p.Stroke(color);
                    p.Op($"{Content.N(c.Width)} w {Ellipse(r)} S");
                    break;
                }
                case CommentKind.Stamp:
                {
                    var r = Inflate(c.Box, -1.5);
                    p.Stroke(color);
                    p.Fill(color);
                    p.Op($"2.5 w 1 j {RoundRect(r, Math.Min(6, r.Height / 4))} S");
                    var label = c.StampLabel.ToUpperInvariant();
                    double size = StampFontSize(label, r);
                    double width = MeasureWidth(label, size, true);
                    p.Text("HeBo", size, r.X + (r.Width - width) / 2, r.Y + r.Height / 2 + size * 0.35, label);
                    break;
                }
            }
        }

        /// <summary>La punta della freccia: i due angoli della base del triangolo.</summary>
        public static (PagePoint A, PagePoint B)? ArrowHead(PagePoint from, PagePoint to, double width)
        {
            double dx = to.X - from.X, dy = to.Y - from.Y;
            double length = Math.Sqrt(dx * dx + dy * dy);
            if (length < 1e-3) return null;
            double ux = dx / length, uy = dy / length, head = Math.Max(6, width * 4);
            return (new PagePoint(to.X - head * ux + head * 0.5 * uy, to.Y - head * uy - head * 0.5 * ux),
                    new PagePoint(to.X - head * ux - head * 0.5 * uy, to.Y - head * uy + head * 0.5 * ux));
        }

        /// <summary>Grandezza della scritta di un timbro: più grande possibile dentro il riquadro.</summary>
        public static double StampFontSize(string label, PageRect r)
        {
            double size = Math.Max(4, r.Height * 0.5);
            double w = MeasureWidth(label, size, true);
            double max = r.Width - 12;
            if (w > max && w > 0) size = Math.Max(4, size * max / w);
            return size;
        }

        private static string Ellipse(PageRect r)
        {
            const double k = 0.5523;
            double cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2, rx = r.Width / 2, ry = r.Height / 2;
            string N(double v) => Content.N(v);
            return $"{N(cx + rx)} {N(cy)} m "
                   + $"{N(cx + rx)} {N(cy + k * ry)} {N(cx + k * rx)} {N(cy + ry)} {N(cx)} {N(cy + ry)} c "
                   + $"{N(cx - k * rx)} {N(cy + ry)} {N(cx - rx)} {N(cy + k * ry)} {N(cx - rx)} {N(cy)} c "
                   + $"{N(cx - rx)} {N(cy - k * ry)} {N(cx - k * rx)} {N(cy - ry)} {N(cx)} {N(cy - ry)} c "
                   + $"{N(cx + k * rx)} {N(cy - ry)} {N(cx + rx)} {N(cy - k * ry)} {N(cx + rx)} {N(cy)} c h";
        }

        private static string RoundRect(PageRect r, double radius)
        {
            const double k = 0.5523;
            double x1 = r.X, y1 = r.Y, x2 = r.Right, y2 = r.Bottom, d = radius, kd = radius * (1 - k);
            string N(double v) => Content.N(v);
            return $"{N(x1 + d)} {N(y1)} m {N(x2 - d)} {N(y1)} l {N(x2 - kd)} {N(y1)} {N(x2)} {N(y1 + kd)} {N(x2)} {N(y1 + d)} c "
                   + $"{N(x2)} {N(y2 - d)} l {N(x2)} {N(y2 - kd)} {N(x2 - kd)} {N(y2)} {N(x2 - d)} {N(y2)} c "
                   + $"{N(x1 + d)} {N(y2)} l {N(x1 + kd)} {N(y2)} {N(x1)} {N(y2 - kd)} {N(x1)} {N(y2 - d)} c "
                   + $"{N(x1)} {N(y1 + d)} l {N(x1)} {N(y1 + kd)} {N(x1 + kd)} {N(y1)} {N(x1 + d)} {N(y1)} c h";
        }

        // ---- Testo --------------------------------------------------------------------------------------

        private static XGraphics? _measure;

        private static XGraphics Measure
        {
            get
            {
                PdfFonts.Install();
                return _measure ??= XGraphics.CreateMeasureContext(new XSize(2000, 2000), XGraphicsUnit.Point, XPageDirection.Downwards);
            }
        }

        /// <summary>Larghezza del testo in Helvetica (misurata con il carattere senza grazie, che ha le stesse misure).</summary>
        public static double MeasureWidth(string text, double size, bool bold)
        {
            lock (typeof(PdfComments))
                return Measure.MeasureString(text.Length == 0 ? " " : text, PdfEditor.Font(FontFamilyKind.Sans, size, bold)).Width;
        }

        /// <summary>Le righe del testo che va a capo nella larghezza indicata.</summary>
        public static IReadOnlyList<string> WrapText(string text, double size, double width, bool bold)
        {
            lock (typeof(PdfComments))
                return PdfEditor.WrapLines(Measure, text, PdfEditor.Font(FontFamilyKind.Sans, size, bold), width).ToList();
        }

        /// <summary>Stringa letterale del PDF in WinAnsi; i caratteri che non ci sono diventano "?".</summary>
        private static string Literal(string text)
        {
            var sb = new StringBuilder("(");
            foreach (char ch in text)
            {
                byte b = WinAnsi(ch) ?? (byte)'?';
                if (b is (byte)'(' or (byte)')' or (byte)'\\') sb.Append('\\').Append((char)b);
                else if (b < 32 || b > 126) sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
                else sb.Append((char)b);
            }
            return sb.Append(')').ToString();
        }

        private static byte? WinAnsi(char c)
        {
            if (c < 0x80 || (c >= 0xA0 && c <= 0xFF)) return (byte)c;
            return c switch
            {
                '€' => 0x80, '‚' => 0x82, 'ƒ' => 0x83, '„' => 0x84, '…' => 0x85, '†' => 0x86, '‡' => 0x87, 'ˆ' => 0x88,
                '‰' => 0x89, 'Š' => 0x8A, '‹' => 0x8B, 'Œ' => 0x8C, 'Ž' => 0x8E, '‘' => 0x91, '’' => 0x92, '“' => 0x93,
                '”' => 0x94, '•' => 0x95, '–' => 0x96, '—' => 0x97, '˜' => 0x98, '™' => 0x99, 'š' => 0x9A, '›' => 0x9B,
                'œ' => 0x9C, 'ž' => 0x9E, 'Ÿ' => 0x9F,
                _ => null,
            };
        }

        // ---- Utilità sui dizionari ------------------------------------------------------------------------

        private static PdfItem? Resolve(PdfItem? item) => item is PdfReference r ? r.Value : item;

        private static string? Name(PdfDictionary d, string key) => Resolve(d.Elements[key]) is PdfName n ? n.Value : null;

        private static string Text(PdfDictionary d, string key) => Resolve(d.Elements[key]) switch
        {
            PdfString s => s.Value,
            PdfName n => n.Value,
            _ => "",
        };

        private static int Int(PdfDictionary d, string key) => Resolve(d.Elements[key]) switch
        {
            PdfInteger i => i.Value,
            PdfReal r => (int)r.Value,
            _ => 0,
        };

        private static double Number(PdfItem? item) => item switch
        {
            PdfInteger i => i.Value,
            PdfLongInteger l => l.Value,
            PdfReal r => r.Value,
            _ => 0,
        };

        private static List<double> Numbers(PdfDictionary d, string key) =>
            Resolve(d.Elements[key]) is PdfArray a ? a.Elements.Select(e => Number(Resolve(e))).ToList() : new List<double>();

        private static PdfString Str(string text) => new(text, PdfStringEncoding.Unicode);

        private static DateTime? DateOf(PdfDictionary d)
        {
            var m = Text(d, "/M");
            if (m.Length == 0) m = Text(d, "/CreationDate");
            return m.Length > 0 ? PdfFile.ParseDate(m) : null;
        }

        private static string PdfDate(DateTime date)
        {
            var offset = TimeZoneInfo.Local.GetUtcOffset(date);
            string sign = offset < TimeSpan.Zero ? "-" : "+";
            return $"D:{date:yyyyMMddHHmmss}{sign}{Math.Abs(offset.Hours):00}'{Math.Abs(offset.Minutes):00}'";
        }

        private static Argb ColorOf(PdfDictionary d, CommentKind kind)
        {
            var c = Numbers(d, "/C");
            byte alpha = Resolve(d.Elements["/CA"]) is { } ca ? (byte)Math.Round(Math.Clamp(Number(ca), 0, 1) * 255) : (byte)255;
            if (kind == CommentKind.Highlight && alpha == 255) alpha = 128;
            static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
            return c.Count switch
            {
                1 => Argb.FromRgb(B(c[0]), B(c[0]), B(c[0]), alpha),
                3 => Argb.FromRgb(B(c[0]), B(c[1]), B(c[2]), alpha),
                4 => Argb.FromRgb(B((1 - c[0]) * (1 - c[3])), B((1 - c[1]) * (1 - c[3])), B((1 - c[2]) * (1 - c[3])), alpha),
                _ => kind switch
                {
                    CommentKind.Highlight => new Argb(0x80FFE14D),
                    CommentKind.Note => new Argb(0xFFFFD54F),
                    _ => Argb.FromRgb(0xD3, 0x2F, 0x2F, alpha),
                },
            };
        }

        private static double BorderWidth(PdfDictionary d)
        {
            if (Resolve(d.Elements["/BS"]) is PdfDictionary bs && Resolve(bs.Elements["/W"]) is { } w) return Number(w);
            if (Resolve(d.Elements["/Border"]) is PdfArray b && b.Elements.Count >= 3) return Number(Resolve(b.Elements[2]));
            return 1;
        }

        /// <summary>Grandezza e colore del testo da /DA ("/Helv 12 Tf 0 0 1 rg").</summary>
        private static (double Size, Argb Color) ParseDa(string da)
        {
            var parts = da.Split(new[] { ' ', '\n', '\r', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            double size = 12;
            var color = Argb.Black;
            static bool Num(string s, out double v) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v);
            static byte B(double v) => (byte)Math.Round(Math.Clamp(v, 0, 1) * 255);
            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] == "Tf" && i >= 1 && Num(parts[i - 1], out var s) && s > 0) size = s;
                else if (parts[i] == "rg" && i >= 3 && Num(parts[i - 3], out var r) && Num(parts[i - 2], out var g) && Num(parts[i - 1], out var b)) color = Argb.FromRgb(B(r), B(g), B(b));
                else if (parts[i] == "g" && i >= 1 && Num(parts[i - 1], out var gray)) color = Argb.FromRgb(B(gray), B(gray), B(gray));
            }
            return (size, color);
        }
    }
}

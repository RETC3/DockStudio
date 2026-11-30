using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace DockPDF.Engine
{
    /// <summary>
    /// I link del PDF come annotazioni /Link: lettura (con la destinazione presa da PDFium), modifica al salvataggio
    /// (i link non toccati restano come sono) e ricerca degli indirizzi web scritti nel testo.
    /// </summary>
    public static partial class PdfLinks
    {
        public static IReadOnlyList<EditableLink> Read(string path, string? password, PdfFile view)
        {
            using var document = PdfForms.OpenForRead(path, password);
            return Read(document, view);
        }

        public static IReadOnlyList<EditableLink> Read(byte[] bytes, PdfFile view)
        {
            using var document = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Modify);
            return Read(document, view);
        }

        public static IReadOnlyList<EditableLink> Read(PdfDocument document, PdfFile view)
        {
            var result = new List<EditableLink>();
            var ids = new HashSet<string>();
            int pages = Math.Min(view.PageCount, document.PageCount);
            for (int p = 0; p < pages; p++)
            {
                if (Resolve(document.Pages[p].Elements["/Annots"]) is not PdfArray annots) continue;
                var g = view.Geometry(p);
                // le destinazioni le sa già leggere PDFium (anche quelle con nome): si abbinano per riquadro
                var known = view.Links(p);
                for (int i = 0; i < annots.Elements.Count; i++)
                {
                    if (Resolve(annots.Elements[i]) is not PdfDictionary dict) continue;
                    if (Name(dict, "/Subtype") != "/Link") continue;
                    if (Resolve(dict.Elements["/Rect"]) is not PdfArray rect || rect.Elements.Count < 4) continue;
                    var n = rect.Elements.Take(4).Select(e => Number(Resolve(e))).ToArray();
                    var box = g.ToView(Math.Min(n[0], n[2]), Math.Min(n[1], n[3]), Math.Max(n[0], n[2]), Math.Max(n[1], n[3]));
                    var match = known.FirstOrDefault(k => Math.Abs(k.Box.X - box.X) < 0.6 && Math.Abs(k.Box.Y - box.Y) < 0.6
                                                          && Math.Abs(k.Box.Width - box.Width) < 0.6 && Math.Abs(k.Box.Height - box.Height) < 0.6);
                    string id = Resolve(dict.Elements["/NM"]) is PdfString nm && nm.Value.Length > 0 ? nm.Value : $"link-{p}-{i}";
                    if (!ids.Add(id))
                    {
                        id = EditableLink.NewId();
                        ids.Add(id);
                    }
                    string? url = match?.Url;
                    int target = url == null ? match?.Page ?? -1 : -1;
                    result.Add(new EditableLink(id, p, box, url, target) { Source = i });
                }
            }
            return result;
        }

        /// <summary>
        /// Prepara le modifiche ai link: i dizionari si trovano subito (gli indici valgono finché non si toglie
        /// niente), poi l'azione restituita applica i cambiamenti. Così altre modifiche alle annotazioni
        /// (i commenti) si possono fare nel mezzo.
        /// </summary>
        public static Action Prepare(PdfDocument document, IReadOnlyList<PageGeometry> geometry,
            IReadOnlyList<EditableLink> original, IReadOnlyList<EditableLink> current)
        {
            var dicts = new Dictionary<string, PdfDictionary>();
            foreach (var o in original)
            {
                if (o.Source < 0 || o.Page >= document.PageCount) continue;
                if (Resolve(document.Pages[o.Page].Elements["/Annots"]) is PdfArray a && o.Source < a.Elements.Count
                    && Resolve(a.Elements[o.Source]) is PdfDictionary d && Name(d, "/Subtype") == "/Link")
                    dicts[o.Id] = d;
            }
            return () =>
            {
                var currentById = current.ToDictionary(l => l.Id);
                var originalById = original.ToDictionary(l => l.Id);
                foreach (var o in original)
                {
                    if (!dicts.TryGetValue(o.Id, out var dict)) continue;
                    if (!currentById.TryGetValue(o.Id, out var c))
                    {
                        Remove(document, o.Page, dict);
                        continue;
                    }
                    if (c == o) continue;
                    var g = geometry[c.Page];
                    if (c.Page != o.Page)
                    {
                        // spostato su un'altra pagina: si toglie e se ne fa uno nuovo
                        Remove(document, o.Page, dict);
                        Add(document, g, c);
                        continue;
                    }
                    if (c.Box != o.Box)
                    {
                        dict.Elements["/Rect"] = Rect(document, g, c.Box);
                        dict.Elements.Remove("/QuadPoints");
                    }
                    if (c.Url != o.Url || c.TargetPage != o.TargetPage) SetTarget(document, dict, c);
                }
                foreach (var c in current)
                {
                    // già nel file (cambiato sopra, o non toccato anche se non si è ritrovato)
                    if (originalById.TryGetValue(c.Id, out var before) && (dicts.ContainsKey(c.Id) || before == c)) continue;
                    if (c.Page < 0 || c.Page >= document.PageCount || !c.HasTarget) continue;
                    Add(document, geometry[c.Page], c);
                }
            };
        }

        private static void Remove(PdfDocument document, int page, PdfDictionary dict)
        {
            if (Resolve(document.Pages[page].Elements["/Annots"]) is not PdfArray annots) return;
            for (int i = annots.Elements.Count - 1; i >= 0; i--)
                if (ReferenceEquals(Resolve(annots.Elements[i]), dict)) annots.Elements.RemoveAt(i);
        }

        private static void Add(PdfDocument document, PageGeometry g, EditableLink link)
        {
            var page = document.Pages[link.Page];
            var dict = new PdfDictionary(document);
            document.Internals.AddObject(dict);
            dict.Elements["/Type"] = new PdfName("/Annot");
            dict.Elements["/Subtype"] = new PdfName("/Link");
            dict.Elements["/P"] = page.Reference;
            dict.Elements["/NM"] = new PdfString(link.Id);
            dict.Elements["/F"] = new PdfInteger(4);
            dict.Elements["/Border"] = new PdfArray(document, new PdfInteger(0), new PdfInteger(0), new PdfInteger(0));
            dict.Elements["/Rect"] = Rect(document, g, link.Box);
            SetTarget(document, dict, link);
            if (Resolve(page.Elements["/Annots"]) is not PdfArray annots)
            {
                annots = new PdfArray(document);
                page.Elements["/Annots"] = annots;
            }
            annots.Elements.Add(dict.Reference!);
        }

        private static PdfArray Rect(PdfDocument document, PageGeometry g, PageRect box)
        {
            var a = g.FromView(box.X, box.Y);
            var b = g.FromView(box.Right, box.Bottom);
            return new PdfArray(document, new PdfReal(Math.Min(a.X, b.X)), new PdfReal(Math.Min(a.Y, b.Y)),
                new PdfReal(Math.Max(a.X, b.X)), new PdfReal(Math.Max(a.Y, b.Y)));
        }

        private static void SetTarget(PdfDocument document, PdfDictionary dict, EditableLink link)
        {
            if (!link.HasTarget) return;
            dict.Elements.Remove("/Dest");
            dict.Elements.Remove("/A");
            if (link.Url != null)
            {
                var action = new PdfDictionary(document);
                action.Elements["/Type"] = new PdfName("/Action");
                action.Elements["/S"] = new PdfName("/URI");
                action.Elements["/URI"] = new PdfString(link.Url);
                dict.Elements["/A"] = action;
            }
            else if (link.TargetPage >= 0 && link.TargetPage < document.PageCount)
            {
                // la pagina intera nella finestra
                dict.Elements["/Dest"] = new PdfArray(document, document.Pages[link.TargetPage].Reference!, new PdfName("/Fit"));
            }
        }

        // ---- Indirizzi web nel testo ------------------------------------------------------------------------

        [GeneratedRegex(@"\b(?:https?://|www\.)[^\s<>""'«»“”]+", RegexOptions.IgnoreCase)]
        private static partial Regex UrlPattern();

        /// <summary>Gli indirizzi web scritti nel testo della pagina, con i riquadri che occupano.</summary>
        public static IReadOnlyList<(string Url, IReadOnlyList<PageRect> Boxes)> FindUrls(PdfFile file, int page)
        {
            var result = new List<(string, IReadOnlyList<PageRect>)>();
            var text = file.Text(page);
            foreach (Match m in UrlPattern().Matches(text))
            {
                // la punteggiatura finale non fa parte dell'indirizzo
                string value = m.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '}');
                if (value.Length < 5) continue;
                var (_, boxes) = file.TextRange(page, m.Index, value.Length);
                if (boxes.Count == 0) continue;
                string url = value.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? "https://" + value : value;
                result.Add((url, boxes));
            }
            return result;
        }

        /// <summary>Il riquadro che contiene tutti quelli indicati.</summary>
        public static PageRect Union(IEnumerable<PageRect> boxes)
        {
            var list = boxes.ToList();
            double x1 = list.Min(b => b.X), y1 = list.Min(b => b.Y), x2 = list.Max(b => b.Right), y2 = list.Max(b => b.Bottom);
            return new PageRect(x1, y1, x2 - x1, y2 - y1);
        }

        // ---- Utilità ------------------------------------------------------------------------------------

        private static PdfItem? Resolve(PdfItem? item) => item is PdfReference r ? r.Value : item;

        private static string? Name(PdfDictionary d, string key) => Resolve(d.Elements[key]) is PdfName n ? n.Value : null;

        private static double Number(PdfItem? item) => item switch
        {
            PdfInteger i => i.Value,
            PdfLongInteger l => l.Value,
            PdfReal r => r.Value,
            _ => 0,
        };
    }
}

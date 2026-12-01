using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace DockPDF.Engine
{
    /// <summary>
    /// Il modulo oltre i campi: appiattire (campi e commenti diventano parte della pagina), esportare e importare i
    /// dati (XFDF, FDF), raccogliere i dati di più moduli in un CSV e trovare da soli i campi di un modulo stampato.
    /// </summary>
    public static class PdfFormData
    {
        private const int FlagHidden = 2;
        private const int FlagNoView = 32;

        // ---- Appiattire ---------------------------------------------------------------------------------

        /// <summary>
        /// Disegna nella pagina l'aspetto dei campi (<paramref name="fields"/>) e/o dei commenti
        /// (<paramref name="comments"/>) e toglie le annotazioni: si vedono e si stampano ovunque, ma non si
        /// modificano più. I link restano.
        /// </summary>
        public static byte[] Flatten(byte[] bytes, bool fields, bool comments)
        {
            using var document = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Modify);
            int counter = 0;
            for (int p = 0; p < document.PageCount; p++)
            {
                var page = document.Pages[p];
                if (R(page.Elements["/Annots"]) is not PdfArray annots) continue;
                var content = new StringBuilder();
                var keep = new List<PdfItem>();
                foreach (var item in annots.Elements)
                {
                    if (R(item) is not PdfDictionary annot)
                    {
                        keep.Add(item);
                        continue;
                    }
                    string subtype = R(annot.Elements["/Subtype"]) is PdfName n ? n.Value : "";
                    bool widget = subtype == "/Widget";
                    bool flatten = widget ? fields : comments && subtype is not ("/Link" or "/Popup");
                    if (subtype == "/Popup" && comments)
                    {
                        // la finestrella del commento sparisce con lui
                        continue;
                    }
                    if (!flatten)
                    {
                        keep.Add(item);
                        continue;
                    }
                    int flags = R(annot.Elements["/F"]) is PdfInteger f ? f.Value : 0;
                    if ((flags & (FlagHidden | FlagNoView)) != 0) continue;
                    var form = AppearanceOf(document, annot);
                    if (form == null || R(annot.Elements["/Rect"]) is not PdfArray rect || rect.Elements.Count < 4) continue;
                    var r = rect.Elements.Take(4).Select(PdfForms.Number).ToArray();
                    double rx0 = Math.Min(r[0], r[2]), ry0 = Math.Min(r[1], r[3]), rx1 = Math.Max(r[0], r[2]), ry1 = Math.Max(r[1], r[3]);
                    var (bx0, by0, bx1, by1) = TransformedBox(form);
                    if (bx1 - bx0 < 1e-6 || by1 - by0 < 1e-6) continue;
                    double sx = (rx1 - rx0) / (bx1 - bx0), sy = (ry1 - ry0) / (by1 - by0);
                    double tx = rx0 - bx0 * sx, ty = ry0 - by0 * sy;
                    string name = "/DockFlat" + (++counter);
                    AddXObject(document, page, name, form);
                    content.Append(FormattableString.Invariant($"q {sx:0.#####} 0 0 {sy:0.#####} {tx:0.###} {ty:0.###} cm {name} Do Q\n"));
                }
                if (content.Length == 0 && keep.Count == annots.Elements.Count) continue;
                annots.Elements.Clear();
                foreach (var k in keep) annots.Elements.Add(k);
                if (annots.Elements.Count == 0) page.Elements.Remove("/Annots");
                if (content.Length > 0)
                {
                    // il contenuto di prima resta chiuso nel suo stato grafico
                    page.Contents.PrependContent().CreateStream(Encoding.ASCII.GetBytes("q\n"));
                    page.Contents.AppendContent().CreateStream(Encoding.ASCII.GetBytes("Q\n" + content));
                }
            }
            if (fields) document.Internals.Catalog.Elements.Remove("/AcroForm");
            using var output = new MemoryStream();
            document.Save(output, false);
            return output.ToArray();
        }

        /// <summary>L'aspetto normale dell'annotazione (per caselle e pulsanti d'opzione, quello dello stato scelto).</summary>
        private static PdfDictionary? AppearanceOf(PdfDocument document, PdfDictionary annot)
        {
            if (R(annot.Elements["/AP"]) is PdfDictionary ap)
            {
                var normal = R(ap.Elements["/N"]);
                if (normal is PdfDictionary { Stream: not null } stream) return Indirect(document, stream);
                if (normal is PdfDictionary states)
                {
                    string state = R(annot.Elements["/AS"]) is PdfName s ? s.Value : "/Off";
                    if (R(states.Elements[state]) is PdfDictionary { Stream: not null } chosen) return Indirect(document, chosen);
                }
            }
            return null;
        }

        private static PdfDictionary Indirect(PdfDocument document, PdfDictionary form)
        {
            if (form.Reference == null) document.Internals.AddObject(form);
            return form;
        }

        /// <summary>Il riquadro del form XObject dopo la sua matrice (come lo vuole la regola dei lettori per /Rect).</summary>
        private static (double, double, double, double) TransformedBox(PdfDictionary form)
        {
            if (R(form.Elements["/BBox"]) is not PdfArray bbox || bbox.Elements.Count < 4) return (0, 0, 0, 0);
            var b = bbox.Elements.Take(4).Select(PdfForms.Number).ToArray();
            double a = 1, bb = 0, c = 0, d = 1, e = 0, f = 0;
            if (R(form.Elements["/Matrix"]) is PdfArray m && m.Elements.Count >= 6)
            {
                var v = m.Elements.Take(6).Select(PdfForms.Number).ToArray();
                (a, bb, c, d, e, f) = (v[0], v[1], v[2], v[3], v[4], v[5]);
            }
            var xs = new List<double>();
            var ys = new List<double>();
            foreach (var (x, y) in new[] { (b[0], b[1]), (b[2], b[1]), (b[0], b[3]), (b[2], b[3]) })
            {
                xs.Add(a * x + c * y + e);
                ys.Add(bb * x + d * y + f);
            }
            return (xs.Min(), ys.Min(), xs.Max(), ys.Max());
        }

        private static void AddXObject(PdfDocument document, PdfPage page, string name, PdfDictionary form)
        {
            var resources = page.Resources;
            if (R(resources.Elements["/XObject"]) is not PdfDictionary xobjects)
            {
                xobjects = new PdfDictionary(document);
                resources.Elements["/XObject"] = xobjects;
            }
            xobjects.Elements[name] = form.Reference!;
        }

        // ---- Dati del modulo ----------------------------------------------------------------------------

        /// <summary>
        /// Scrive i valori in un file XFDF (il formato dei dati dei moduli di Acrobat). I nomi con il punto
        /// diventano campi uno dentro l'altro.
        /// </summary>
        public static void ExportXfdf(string output, string pdfName, IEnumerable<(string Name, string Value)> values)
        {
            XNamespace ns = "http://ns.adobe.com/xfdf/";
            var root = new XElement(ns + "fields");
            foreach (var (name, value) in values)
            {
                var parent = root;
                var parts = name.Split('.');
                for (int i = 0; i < parts.Length; i++)
                {
                    var existing = parent.Elements(ns + "field").FirstOrDefault(e => (string?)e.Attribute("name") == parts[i]);
                    if (existing == null)
                    {
                        existing = new XElement(ns + "field", new XAttribute("name", parts[i]));
                        parent.Add(existing);
                    }
                    parent = existing;
                }
                parent.Add(new XElement(ns + "value", value));
            }
            var doc = new XDocument(new XDeclaration("1.0", "UTF-8", null),
                new XElement(ns + "xfdf", new XAttribute(XNamespace.Xml + "space", "preserve"),
                    new XElement(ns + "f", new XAttribute("href", pdfName)), root));
            using var writer = XmlWriter.Create(output, new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) });
            doc.Save(writer);
        }

        /// <summary>I valori di un file di dati (XFDF o FDF), per nome completo del campo.</summary>
        public static IReadOnlyDictionary<string, string> ReadData(string path)
        {
            var bytes = File.ReadAllBytes(path);
            var head = Encoding.ASCII.GetString(bytes, 0, Math.Min(bytes.Length, 8));
            return head.StartsWith("%FDF") ? ReadFdf(bytes) : ReadXfdf(bytes);
        }

        private static Dictionary<string, string> ReadXfdf(byte[] bytes)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            var doc = XDocument.Load(new MemoryStream(bytes));
            void Walk(XElement element, string prefix)
            {
                foreach (var field in element.Elements().Where(e => e.Name.LocalName == "field"))
                {
                    string name = (string?)field.Attribute("name") ?? "";
                    string full = prefix.Length == 0 ? name : prefix + "." + name;
                    var value = field.Elements().FirstOrDefault(e => e.Name.LocalName is "value" or "value-richtext");
                    if (value != null) result[full] = value.Value;
                    Walk(field, full);
                }
            }
            foreach (var fields in doc.Descendants().Where(e => e.Name.LocalName == "fields")) Walk(fields, "");
            return result;
        }

        /// <summary>FDF: i campi come /T (nome) /V (valore), anche uno dentro l'altro (/Kids).</summary>
        private static Dictionary<string, string> ReadFdf(byte[] bytes)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            string text = Encoding.Latin1.GetString(bytes);
            foreach (Match m in Regex.Matches(text, @"/T\s*\((?<t>(?:\\.|[^\\)])*)\)\s*/V\s*(?:\((?<v>(?:\\.|[^\\)])*)\)|/(?<n>[^\s/>\]]+))|/V\s*(?:\((?<v2>(?:\\.|[^\\)])*)\)|/(?<n2>[^\s/>\]]+))\s*/T\s*\((?<t2>(?:\\.|[^\\)])*)\)"))
            {
                string name = Unescape(m.Groups["t"].Success ? m.Groups["t"].Value : m.Groups["t2"].Value);
                string value = m.Groups["v"].Success ? Unescape(m.Groups["v"].Value)
                    : m.Groups["n"].Success ? m.Groups["n"].Value
                    : m.Groups["v2"].Success ? Unescape(m.Groups["v2"].Value)
                    : m.Groups["n2"].Value;
                if (name.Length > 0) result[name] = value;
            }
            return result;
        }

        private static string Unescape(string s)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] != '\\' || i + 1 >= s.Length) { sb.Append(s[i]); continue; }
                char n = s[++i];
                sb.Append(n switch { 'n' => '\n', 'r' => '\r', 't' => '\t', _ => n });
            }
            var raw = sb.ToString();
            // stringhe Unicode con il segno iniziale FE FF
            if (raw.Length >= 2 && raw[0] == 'þ' && raw[1] == 'ÿ')
                return Encoding.BigEndianUnicode.GetString(raw.Skip(2).Select(c => (byte)c).ToArray());
            return raw;
        }

        /// <summary>
        /// Raccoglie in un CSV i valori di più moduli compilati (PDF, XFDF o FDF): una riga per file, una colonna
        /// per campo. Restituisce il numero di righe.
        /// </summary>
        public static int MergeCsv(IEnumerable<string> paths, string output)
        {
            var rows = new List<(string File, IReadOnlyDictionary<string, string> Values)>();
            var columns = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var path in paths)
            {
                IReadOnlyDictionary<string, string> values;
                if (Path.GetExtension(path).Equals(".pdf", StringComparison.OrdinalIgnoreCase))
                {
                    using var file = PdfFile.Open(path, null);
                    values = PdfForms.Read(path, null, file).ToDictionary(f => f.Name, ExportValue, StringComparer.Ordinal);
                }
                else
                {
                    values = ReadData(path);
                }
                foreach (var name in values.Keys)
                    if (seen.Add(name)) columns.Add(name);
                rows.Add((Path.GetFileName(path), values));
            }
            string sep = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
            if (sep.Length == 0) sep = ",";
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(sep, new[] { "File" }.Concat(columns).Select(c => Csv(c, sep))));
            foreach (var (file, values) in rows)
                sb.AppendLine(string.Join(sep, new[] { file }.Concat(columns.Select(c => values.TryGetValue(c, out var v) ? v : "")).Select(c => Csv(c, sep))));
            File.WriteAllText(output, sb.ToString(), new UTF8Encoding(true));
            return rows.Count;
        }

        /// <summary>Il valore di un campo come lo scrivono i dati dei moduli: per le caselle lo stato ("Sì" oppure "Off").</summary>
        public static string ExportValue(FormField field) => field.Kind switch
        {
            FormFieldKind.CheckBox => field.Value == "true" ? field.Widgets.Select(w => w.OnState).FirstOrDefault(s => s != null) ?? "Yes" : "Off",
            _ => field.Value,
        };

        private static string Csv(string value, string sep) =>
            value.Contains(sep) || value.Contains('"') || value.Contains('\n') || value.Contains('\r') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;

        // ---- Rilevare i campi ---------------------------------------------------------------------------

        /// <summary>
        /// I campi che un modulo stampato chiede di riempire: righe di trattini bassi o di puntini (campi di testo)
        /// e quadratini (caselle), con il nome preso dall'etichetta che li precede.
        /// </summary>
        public static IReadOnlyList<(DesignFieldKind Kind, PageRect Box, string Label)> Detect(PdfFile file, int page)
        {
            var result = new List<(DesignFieldKind, PageRect, string)>();
            string text = file.Text(page);
            int previousEnd = 0;
            foreach (Match m in Regex.Matches(text, @"_{4,}|\.{6,}|…{3,}|[☐□▢❏❑❒]"))
            {
                var (_, boxes) = file.TextRange(page, m.Index, m.Length);
                if (boxes.Count == 0) { previousEnd = m.Index + m.Length; continue; }
                // l'etichetta: il testo prima, sulla stessa riga
                int lineStart = text.LastIndexOf('\n', Math.Max(0, m.Index - 1)) + 1;
                int from = Math.Max(lineStart, previousEnd);
                string label = Label(text[from..m.Index]);
                previousEnd = m.Index + m.Length;
                bool box = m.Length == 1;
                if (box)
                {
                    var b = PdfLinks.Union(boxes);
                    double s = Math.Max(8, Math.Max(b.Width, b.Height));
                    result.Add((DesignFieldKind.CheckBox, new PageRect(b.X + b.Width / 2 - s / 2, b.Y + b.Height / 2 - s / 2, s, s), Label(LabelAfter(text, m.Index + 1))));
                    continue;
                }
                // una riga per riquadro (i trattini possono andare a capo)
                foreach (var line in boxes.GroupBy(b => Math.Round(b.Bottom / 4)).Select(g => PdfLinks.Union(g)))
                {
                    double height = 14;
                    if (from < m.Index)
                    {
                        var (_, labelBoxes) = file.TextRange(page, from, m.Index - from);
                        var near = labelBoxes.Where(b => Math.Abs(b.Bottom - line.Bottom) < 6).ToList();
                        if (near.Count > 0) height = Math.Clamp(near.Max(b => b.Height) * 1.6, 14, 24);
                    }
                    double bottom = m.Value[0] == '_' ? line.Bottom + 1 : line.Bottom + 2;
                    result.Add((DesignFieldKind.Text, new PageRect(line.X, bottom - height, Math.Max(12, line.Width), height), label));
                }
            }
            return result;
        }

        private static string LabelAfter(string text, int start)
        {
            int end = text.IndexOfAny(new[] { '\n', '☐', '□', '▢', '❏', '❑', '❒', '_' }, start);
            return end < 0 ? text[start..] : text[start..end];
        }

        /// <summary>Le ultime parole prima del campo, senza i due punti: "Codice fiscale:" → "Codice fiscale".</summary>
        private static string Label(string raw)
        {
            var words = Regex.Replace(raw, @"[\r\n\t]+", " ").Trim().TrimEnd(':', '.', '…', '-', ' ').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var label = string.Join(" ", words.TakeLast(4));
            label = Regex.Replace(label, @"[\[\]\(\)\.]", "").Trim();
            return label.Length > 40 ? label[..40].Trim() : label;
        }

        private static PdfItem? R(PdfItem? item) => item is PdfReference r ? r.Value : item;
    }
}

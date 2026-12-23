using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text;
using Avalonia.Media;

namespace DockPost.Editor
{
    /// <summary>Stile di un pezzo di testo. I valori null seguono quelli predefiniti dell'editor.</summary>
    public readonly record struct RunStyle(
        bool Bold = false, bool Italic = false, bool Underline = false, bool Strike = false,
        Color? Color = null, Color? Highlight = null, string? Font = null, double? Size = null, string? Link = null);

    public sealed class Run
    {
        public Run(string text, RunStyle style) { Text = text; Style = style; }
        public string Text { get; set; }
        public RunStyle Style { get; set; }
        public Run Clone() => new(Text, Style);
    }

    public enum ListKind { None, Bullet, Number }

    /// <summary>Un paragrafo: testo a pezzi con stile, allineamento, elenco, rientro; oppure un'immagine.</summary>
    public sealed class Para
    {
        public List<Run> Runs { get; set; } = new();
        public TextAlignment Align { get; set; } = TextAlignment.Left;
        public ListKind List { get; set; }
        public int Indent { get; set; }

        /// <summary>Immagine (il paragrafo allora non ha testo).</summary>
        public byte[]? Image { get; set; }
        public string ImageName { get; set; } = "immagine.png";
        public string ImageType { get; set; } = "image/png";

        /// <summary>Larghezza scelta per l'immagine in pixel (null = quella originale).</summary>
        public double? ImageWidth { get; set; }

        /// <summary>Il paragrafo fa parte della firma: cambiando account o firma si sostituisce.</summary>
        public bool Signature { get; set; }

        /// <summary>Immagine con il testo accanto, a destra: i paragrafi che la seguono con <see cref="Beside"/>.</summary>
        public bool ImageBeside { get; set; }

        /// <summary>Riga verticale tra l'immagine e il testo accanto.</summary>
        public bool BesideRule { get; set; }

        /// <summary>Paragrafo di testo a destra dell'immagine che lo precede (vedi <see cref="ImageBeside"/>).</summary>
        public bool Beside { get; set; }

        public string Text => string.Concat(Runs.Select(r => r.Text));
        public int Length => Image != null ? 1 : Runs.Sum(r => r.Text.Length);

        public Para Clone() => new()
        {
            Runs = Runs.Select(r => r.Clone()).ToList(), Align = Align, List = List, Indent = Indent,
            Image = Image, ImageName = ImageName, ImageType = ImageType, ImageWidth = ImageWidth, Signature = Signature,
            ImageBeside = ImageBeside, BesideRule = BesideRule, Beside = Beside,
        };

        /// <summary>Stile del carattere prima di <paramref name="offset"/> (quello che si continua scrivendo).</summary>
        public RunStyle StyleAt(int offset)
        {
            int pos = 0;
            RunStyle last = default;
            foreach (var r in Runs)
            {
                last = r.Style;
                if (offset > pos && offset <= pos + r.Text.Length) return r.Style;
                pos += r.Text.Length;
            }
            return offset == 0 && Runs.Count > 0 ? Runs[0].Style : last;
        }

        /// <summary>Divide i pezzi in modo che <paramref name="offset"/> cada tra due pezzi; restituisce l'indice del pezzo che inizia lì.</summary>
        public int SplitAt(int offset)
        {
            int pos = 0;
            for (int i = 0; i < Runs.Count; i++)
            {
                var r = Runs[i];
                if (offset == pos) return i;
                if (offset < pos + r.Text.Length)
                {
                    var cut = offset - pos;
                    Runs.Insert(i + 1, new Run(r.Text[cut..], r.Style));
                    r.Text = r.Text[..cut];
                    return i + 1;
                }
                pos += r.Text.Length;
            }
            return Runs.Count;
        }

        /// <summary>Unisce i pezzi vicini con lo stesso stile e toglie quelli vuoti.</summary>
        public void Normalize()
        {
            for (int i = Runs.Count - 1; i >= 0; i--)
            {
                if (Runs[i].Text.Length == 0 && Runs.Count > 1) { Runs.RemoveAt(i); continue; }
                if (i > 0 && Runs[i - 1].Style == Runs[i].Style)
                {
                    Runs[i - 1].Text += Runs[i].Text;
                    Runs.RemoveAt(i);
                }
            }
            if (Runs.Count == 0) Runs.Add(new Run("", default));
        }
    }

    /// <summary>Posizione nel documento: paragrafo e carattere.</summary>
    public readonly record struct Pos(int Para, int Offset) : IComparable<Pos>
    {
        public int CompareTo(Pos other) => Para != other.Para ? Para.CompareTo(other.Para) : Offset.CompareTo(other.Offset);
        public static bool operator <(Pos a, Pos b) => a.CompareTo(b) < 0;
        public static bool operator >(Pos a, Pos b) => a.CompareTo(b) > 0;
        public static bool operator <=(Pos a, Pos b) => a.CompareTo(b) <= 0;
        public static bool operator >=(Pos a, Pos b) => a.CompareTo(b) >= 0;
    }

    /// <summary>
    /// Il documento dell'editor e le operazioni che lo cambiano: scrivere, cancellare, dividere i paragrafi,
    /// applicare stili a un intervallo; più l'esportazione in HTML e in testo semplice per l'invio.
    /// Nessuna dipendenza dalla parte grafica (si prova senza schermo).
    /// </summary>
    public sealed class RichDocument
    {
        public List<Para> Paras { get; private set; } = new() { new Para { Runs = { new Run("", default) } } };

        public RichDocument Clone() => new() { Paras = Paras.Select(p => p.Clone()).ToList() };

        public Pos End => new(Paras.Count - 1, Paras[^1].Length);

        public Pos Clamp(Pos p)
        {
            int para = Math.Clamp(p.Para, 0, Paras.Count - 1);
            return new Pos(para, Math.Clamp(p.Offset, 0, Paras[para].Length));
        }

        public bool IsEmpty => Paras.Count == 1 && Paras[0].Image == null && Paras[0].Length == 0;

        // ---- Modifiche ------------------------------------------------------------------------------------

        /// <summary>Scrive il testo in <paramref name="at"/>; "\n" divide i paragrafi. Restituisce la posizione dopo il testo.</summary>
        public Pos Insert(Pos at, string text, RunStyle style)
        {
            at = Clamp(at);
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                if (i > 0) at = SplitParagraph(at);
                if (lines[i].Length == 0) continue;
                var para = Paras[at.Para];
                if (para.Image != null) { at = SplitParagraph(new Pos(at.Para, para.Length)); para = Paras[at.Para]; }
                int index = para.SplitAt(at.Offset);
                para.Runs.Insert(index, new Run(lines[i], style));
                para.Normalize();
                at = new Pos(at.Para, at.Offset + lines[i].Length);
            }
            return at;
        }

        /// <summary>Divide il paragrafo (Invio): il nuovo prende allineamento, elenco e rientro.</summary>
        public Pos SplitParagraph(Pos at)
        {
            at = Clamp(at);
            var para = Paras[at.Para];
            // una riga nuova sopra o sotto la firma è testo del messaggio, non firma
            bool first = at.Para == 0 || !Paras[at.Para - 1].Signature;
            bool last = at.Para == Paras.Count - 1 || !Paras[at.Para + 1].Signature;
            bool below = last && at.Offset > 0 && at.Offset == para.Length;
            var next = new Para { Align = para.Align, List = para.List, Indent = para.Indent, Signature = para.Signature && !below, Beside = para.Beside };
            if (para.Image == null && first && at.Offset == 0 && para.Length > 0) para.Signature = false;
            if (para.Image != null)
            {
                next.List = ListKind.None;
                // dopo un'immagine con il testo accanto, la riga nuova va accanto a lei
                next.Beside = at.Offset > 0 ? para.ImageBeside : para.Beside;
                next.Runs.Add(new Run("", default));
                Paras.Insert(at.Offset == 0 ? at.Para : at.Para + 1, next);
                return new Pos(at.Offset == 0 ? at.Para + 1 : at.Para + 1, 0);
            }
            int index = para.SplitAt(at.Offset);
            var style = para.StyleAt(at.Offset);
            next.Runs = para.Runs.Skip(index).ToList();
            para.Runs = para.Runs.Take(index).ToList();
            if (para.Runs.Count == 0) para.Runs.Add(new Run("", style));
            if (next.Runs.Count == 0) next.Runs.Add(new Run("", style));
            para.Normalize();
            next.Normalize();
            Paras.Insert(at.Para + 1, next);
            return new Pos(at.Para + 1, 0);
        }

        /// <summary>Cancella l'intervallo [a, b) (anche tra paragrafi). Restituisce la posizione rimasta.</summary>
        public Pos Delete(Pos a, Pos b)
        {
            a = Clamp(a);
            b = Clamp(b);
            if (b < a) (a, b) = (b, a);
            if (a == b) return a;
            if (a.Para == b.Para)
            {
                var para = Paras[a.Para];
                if (para.Image != null) { Paras.RemoveAt(a.Para); EnsureOne(); return Clamp(new Pos(a.Para, 0)); }
                int i1 = para.SplitAt(a.Offset);
                int i2 = para.SplitAt(b.Offset);
                para.Runs.RemoveRange(i1, i2 - i1);
                para.Normalize();
                return a;
            }
            var first = Paras[a.Para];
            var last = Paras[b.Para];
            // un'immagine non si unisce al testo: se l'intervallo finisce prima di lei, resta com'è
            if (last.Image != null && b.Offset == 0)
                return Delete(a, new Pos(b.Para - 1, Paras[b.Para - 1].Length));
            if (first.Image != null)
            {
                Paras.RemoveRange(a.Para, b.Para - a.Para);
                var r = Delete(new Pos(a.Para, 0), new Pos(a.Para, b.Offset));
                return r;
            }
            first.Runs = first.Runs.Take(first.SplitAt(a.Offset)).ToList();
            if (last.Image == null)
            {
                int cut = last.SplitAt(b.Offset);
                first.Runs.AddRange(last.Runs.Skip(cut));
            }
            Paras.RemoveRange(a.Para + 1, b.Para - a.Para);
            first.Normalize();
            return a;
        }

        private void EnsureOne()
        {
            if (Paras.Count == 0) Paras.Add(new Para { Runs = { new Run("", default) } });
        }

        /// <summary>Applica una trasformazione dello stile ai caratteri di [a, b).</summary>
        public void ApplyStyle(Pos a, Pos b, Func<RunStyle, RunStyle> change)
        {
            if (b < a) (a, b) = (b, a);
            for (int p = a.Para; p <= b.Para && p < Paras.Count; p++)
            {
                var para = Paras[p];
                if (para.Image != null) continue;
                int start = p == a.Para ? a.Offset : 0;
                int end = p == b.Para ? b.Offset : para.Length;
                if (end <= start) continue;
                int i1 = para.SplitAt(start);
                int i2 = para.SplitAt(end);
                for (int i = i1; i < i2; i++) para.Runs[i].Style = change(para.Runs[i].Style);
                para.Normalize();
            }
        }

        /// <summary>True se tutti i caratteri di [a, b) soddisfano la condizione (per i pulsanti attivi della barra).</summary>
        public bool All(Pos a, Pos b, Func<RunStyle, bool> test)
        {
            if (b < a) (a, b) = (b, a);
            bool any = false;
            for (int p = a.Para; p <= b.Para && p < Paras.Count; p++)
            {
                var para = Paras[p];
                int start = p == a.Para ? a.Offset : 0;
                int end = p == b.Para ? b.Offset : para.Length;
                int pos = 0;
                foreach (var r in para.Runs)
                {
                    int rs = pos, re = pos + r.Text.Length;
                    pos = re;
                    if (re <= start || rs >= end) continue;
                    any = true;
                    if (!test(r.Style)) return false;
                }
            }
            return any;
        }

        public IEnumerable<Para> ParagraphsIn(Pos a, Pos b)
        {
            if (b < a) (a, b) = (b, a);
            for (int p = a.Para; p <= b.Para && p < Paras.Count; p++) yield return Paras[p];
        }

        public Pos InsertImage(Pos at, byte[] data, string name, string type)
        {
            at = Clamp(at);
            var para = Paras[at.Para];
            int index;
            if (para.Image == null && para.Length == 0) { Paras.RemoveAt(at.Para); index = at.Para; }
            else if (at.Offset == 0 && para.Image == null) index = at.Para;
            else { SplitParagraph(at); index = at.Para + 1; }
            Paras.Insert(index, new Para { Image = data, ImageName = name, ImageType = type, Signature = para.Signature, Runs = { new Run("", default) } });
            if (index + 1 >= Paras.Count || Paras[index + 1].Image != null)
                Paras.Insert(index + 1, new Para { Signature = para.Signature, Runs = { new Run("", default) } });
            return new Pos(index + 1, 0);
        }

        /// <summary>Mette i paragrafi di un altro documento in <paramref name="at"/>; restituisce la posizione alla fine.</summary>
        public Pos InsertDocument(Pos at, RichDocument other)
        {
            at = Clamp(at);
            var para = Paras[at.Para];
            bool signature = para.Signature;
            int index = at.Para;
            if (para.Image == null && para.Length == 0) Paras.RemoveAt(index);
            else if (at.Offset > 0)
            {
                SplitParagraph(at);
                index++;
                if (Paras[index].Image == null && Paras[index].Length == 0) Paras.RemoveAt(index);
            }
            var added = other.Paras.Select(p => p.Clone()).ToList();
            foreach (var p in added) p.Signature = signature;
            Paras.InsertRange(index, added);
            return new Pos(index + added.Count - 1, added[^1].Length);
        }

        // ---- Immagine accanto al testo -------------------------------------------------------------------

        /// <summary>
        /// Quanti paragrafi dopo l'immagine in <paramref name="image"/> le stanno accanto (0 se non ha il testo accanto).
        /// </summary>
        public int BesideCount(int image)
        {
            if (image < 0 || image >= Paras.Count || Paras[image] is not { Image: not null, ImageBeside: true }) return 0;
            int n = 0;
            while (image + 1 + n < Paras.Count && Paras[image + 1 + n] is { Image: null, Beside: true }) n++;
            return n;
        }

        /// <summary>
        /// Mette il testo accanto all'immagine (i paragrafi che la seguono, fino alla prima riga vuota o immagine)
        /// oppure lo rimette sotto.
        /// </summary>
        public void SetBeside(Para image, bool beside, bool rule)
        {
            int index = Paras.IndexOf(image);
            if (index < 0 || image.Image == null) return;
            for (int i = index + 1; i < Paras.Count && Paras[i].Image == null && Paras[i].Beside; i++) Paras[i].Beside = false;
            image.ImageBeside = beside;
            image.BesideRule = beside && rule;
            if (!beside) return;
            int j = index + 1;
            if (j >= Paras.Count || Paras[j].Image != null) Paras.Insert(j, new Para { Signature = image.Signature, Runs = { new Run("", default) } });
            Paras[j].Beside = true;
            for (j++; j < Paras.Count && Paras[j].Image == null && Paras[j].Length > 0; j++) Paras[j].Beside = true;
        }

        // ---- Firma nel messaggio --------------------------------------------------------------------------

        public IEnumerable<Para> SignatureParas => Paras.Where(p => p.Signature);

        /// <summary>
        /// Mette la firma al posto di quella che c'è, oppure in fondo dopo una riga vuota; null la toglie.
        /// Il resto del testo non cambia.
        /// </summary>
        public void SetSignature(RichDocument? signature)
        {
            int index = Paras.FindIndex(p => p.Signature);
            Paras.RemoveAll(p => p.Signature);
            if (signature != null && !signature.IsEmpty)
            {
                if (index < 0)
                {
                    bool blank = Paras.Count > 1 && Paras[^1].Image == null && Paras[^1].Length == 0;
                    if (!blank) Paras.Add(new Para { Runs = { new Run("", default) } });
                    index = Paras.Count;
                }
                var added = signature.Paras.Select(p => p.Clone()).ToList();
                foreach (var p in added) p.Signature = true;
                Paras.InsertRange(index, added);
            }
            EnsureOne();
        }

        public string TextIn(Pos a, Pos b)
        {
            if (b < a) (a, b) = (b, a);
            var sb = new StringBuilder();
            for (int p = a.Para; p <= b.Para && p < Paras.Count; p++)
            {
                var text = Paras[p].Text;
                int start = p == a.Para ? Math.Min(a.Offset, text.Length) : 0;
                int end = p == b.Para ? Math.Min(b.Offset, text.Length) : text.Length;
                sb.Append(text[start..Math.Max(start, end)]);
                if (p < b.Para) sb.Append('\n');
            }
            return sb.ToString();
        }

        // ---- Esportazione ---------------------------------------------------------------------------------

        public string ToPlainText()
        {
            var sb = new StringBuilder();
            int number = 0;
            foreach (var p in Paras)
            {
                if (p.Image != null) { sb.AppendLine("[" + p.ImageName + "]"); number = 0; continue; }
                var pad = new string(' ', p.Indent * 4);
                if (p.List == ListKind.Bullet) { sb.Append(pad).Append("• "); number = 0; }
                else if (p.List == ListKind.Number) sb.Append(pad).Append(++number).Append(". ");
                else { sb.Append(pad); number = 0; }
                sb.AppendLine(p.Text);
            }
            return sb.ToString().TrimEnd('\r', '\n');
        }

        /// <summary>Parole scritte nel messaggio, senza contare la firma.</summary>
        public int WordCount =>
            Paras.Where(p => p.Image == null && !p.Signature).Sum(p => p.Text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Count(w => w.Any(char.IsLetterOrDigit)));

        private static string Css(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

        /// <summary>
        /// HTML del documento (frammento, senza html/body) con il carattere e la dimensione predefiniti; le immagini
        /// diventano "cid:" e finiscono in <paramref name="images"/> per essere allegate nel messaggio.
        /// </summary>
        public string ToHtml(string defaultFont, double defaultSize, List<(string ContentId, string Name, byte[] Data, string ContentType)> images)
        {
            var sb = new StringBuilder($"<div style=\"font-family:{WebUtility.HtmlEncode(defaultFont)},Arial,sans-serif;font-size:{defaultSize:0.#}pt\">");
            ParasHtml(sb, 0, Paras.Count, images);
            sb.Append("</div>");
            return sb.ToString();
        }

        private void ParasHtml(StringBuilder sb, int from, int to, List<(string ContentId, string Name, byte[] Data, string ContentType)> images)
        {
            ListKind open = ListKind.None;
            void CloseList()
            {
                if (open == ListKind.Bullet) sb.Append("</ul>");
                if (open == ListKind.Number) sb.Append("</ol>");
                open = ListKind.None;
            }
            for (int i = from; i < to; i++)
            {
                var p = Paras[i];
                int beside = BesideCount(i);
                if (beside > 0)
                {
                    // immagine a sinistra e testo a destra: una tabella, l'unico modo che tutti i programmi di posta capiscono
                    CloseList();
                    var rule = p.BesideRule ? ";border-right:1px solid #9A9A9A" : "";
                    sb.Append("<table cellpadding=\"0\" cellspacing=\"0\" border=\"0\" style=\"border-collapse:collapse\"><tr>");
                    sb.Append($"<td valign=\"top\" style=\"padding:0 12px 0 0;vertical-align:top{rule}\">");
                    sb.Append(ImageHtml(p, images));
                    sb.Append("</td><td valign=\"top\" style=\"padding:0 0 0 12px;vertical-align:top\">");
                    ParasHtml(sb, i + 1, i + 1 + beside, images);
                    sb.Append("</td></tr></table>");
                    i += beside;
                    continue;
                }
                if (p.List != open)
                {
                    CloseList();
                    if (p.List == ListKind.Bullet) sb.Append("<ul style=\"margin:0\">");
                    if (p.List == ListKind.Number) sb.Append("<ol style=\"margin:0\">");
                    open = p.List;
                }
                var style = new StringBuilder("margin:0");
                if (p.Align != TextAlignment.Left) style.Append(";text-align:").Append(p.Align switch { TextAlignment.Center => "center", TextAlignment.Right => "right", TextAlignment.Justify => "justify", _ => "left" });
                if (p.Indent > 0) style.Append($";margin-left:{p.Indent * 40}px");
                var tag = p.List == ListKind.None ? "p" : "li";
                sb.Append($"<{tag} style=\"{style}\">");
                if (p.Image != null) sb.Append(ImageHtml(p, images));
                else if (p.Length == 0) sb.Append("<br>");
                else foreach (var r in p.Runs) sb.Append(RunHtml(r));
                sb.Append($"</{tag}>");
            }
            CloseList();
        }

        private static string ImageHtml(Para p, List<(string ContentId, string Name, byte[] Data, string ContentType)> images)
        {
            var cid = $"img{images.Count + 1}.{Guid.NewGuid():N}@dockpost";
            images.Add((cid, p.ImageName, p.Image!, p.ImageType));
            // la larghezza come attributo: Outlook non legge quella nello stile
            var width = p.ImageWidth is { } w ? $" width=\"{w:0}\"" : "";
            return $"<img src=\"cid:{cid}\" alt=\"{WebUtility.HtmlEncode(p.ImageName)}\"{width} style=\"max-width:100%\">";
        }

        private static string RunHtml(Run r)
        {
            var text = WebUtility.HtmlEncode(r.Text).Replace("\n", "<br>");
            var s = r.Style;
            var css = new List<string>();
            if (s.Color is { } c) css.Add("color:" + Css(c));
            if (s.Highlight is { } h) css.Add("background-color:" + Css(h));
            if (s.Font != null) css.Add("font-family:" + WebUtility.HtmlEncode(s.Font));
            if (s.Size is { } size) css.Add($"font-size:{size.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)}pt");
            if (css.Count > 0) text = $"<span style=\"{string.Join(";", css)}\">{text}</span>";
            if (s.Bold) text = "<b>" + text + "</b>";
            if (s.Italic) text = "<i>" + text + "</i>";
            if (s.Underline) text = "<u>" + text + "</u>";
            if (s.Strike) text = "<s>" + text + "</s>";
            if (s.Link != null) text = $"<a href=\"{WebUtility.HtmlEncode(s.Link)}\">{text}</a>";
            return text;
        }

        /// <summary>Documento da testo semplice (una riga, un paragrafo).</summary>
        public static RichDocument FromPlainText(string text)
        {
            var doc = new RichDocument();
            doc.Insert(new Pos(0, 0), text, default);
            return doc;
        }

        public static RichDocument FromParas(IEnumerable<Para> paras)
        {
            var doc = new RichDocument { Paras = paras.ToList() };
            doc.EnsureOne();
            return doc;
        }

        /// <summary>Documento dai blocchi della lettura sicura (per incollare HTML).</summary>
        public static RichDocument FromBlocks(IEnumerable<Engine.Block> blocks)
        {
            var doc = new RichDocument { Paras = new List<Para>() };
            foreach (var b in Engine.Blocks.Flatten(blocks))
            {
                switch (b)
                {
                    case Engine.Paragraph p:
                        var para = new Para
                        {
                            List = p.Bullet == null ? ListKind.None : char.IsDigit(p.Bullet[0]) ? ListKind.Number : ListKind.Bullet,
                            Indent = Math.Max(0, p.ListLevel - 1) + p.QuoteLevel,
                        };
                        foreach (var r in p.Runs)
                            para.Runs.Add(new Run(r.Text, new RunStyle(Bold: r.Bold || p.Style is Engine.BlockStyle.Heading1 or Engine.BlockStyle.Heading2 or Engine.BlockStyle.Heading3,
                                Italic: r.Italic, Underline: r.Underline && r.Link == null, Font: r.Monospace ? "Consolas" : null, Link: r.Link,
                                Size: p.Style switch { Engine.BlockStyle.Heading1 => 18, Engine.BlockStyle.Heading2 => 15, _ => null })));
                        para.Normalize();
                        doc.Paras.Add(para);
                        break;
                    case Engine.ImageBlock { Data: { } data } img:
                        doc.Paras.Add(new Para { Image = data, ImageName = img.Alt.Length > 0 ? img.Alt : "immagine.png", Runs = { new Run("", default) } });
                        break;
                }
            }
            doc.EnsureOne();
            return doc;
        }
    }
}

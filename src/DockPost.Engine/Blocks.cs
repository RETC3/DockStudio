using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;

namespace DockPost.Engine
{
    /// <summary>Un pezzo di testo con il suo stile. <see cref="Link"/> è solo http, https o mailto.</summary>
    public sealed record Run(string Text, bool Bold = false, bool Italic = false, bool Underline = false,
        bool Monospace = false, string? Link = null)
    {
        /// <summary>Colore del testo e dello sfondo (0xRRGGBB), se il messaggio li indica.</summary>
        public int? Color { get; init; }
        public int? Background { get; init; }
        /// <summary>Dimensione del carattere in pixel, se il messaggio la indica.</summary>
        public double? Size { get; init; }
    }

    public enum BlockAlign { Default, Left, Center, Right }

    /// <summary><see cref="ReplyHeader"/>: le righe "Da: … Inviato: … Oggetto:" che aprono un messaggio precedente del thread.</summary>
    public enum BlockStyle { Paragraph, Heading1, Heading2, Heading3, Preformatted, ReplyHeader }

    public abstract record Block(int QuoteLevel)
    {
        public BlockAlign Align { get; init; }
    }

    /// <summary>Paragrafo, titolo, riga di elenco (<see cref="Bullet"/> non nullo) o testo preformattato.</summary>
    public sealed record Paragraph(IReadOnlyList<Run> Runs, BlockStyle Style, int QuoteLevel, int ListLevel = 0, string? Bullet = null)
        : Block(QuoteLevel)
    {
        public string PlainText => string.Concat(Runs.Select(r => r.Text));
    }

    public sealed record RuleBlock(int QuoteLevel) : Block(QuoteLevel);

    /// <summary>
    /// Immagine: <see cref="Data"/> se è dentro il messaggio, <see cref="RemoteUrl"/> se sta su un server (si scarica
    /// solo quando l'utente lo chiede, perché direbbe al mittente che il messaggio è stato aperto).
    /// </summary>
    public sealed record ImageBlock(byte[]? Data, string? RemoteUrl, string Alt, int QuoteLevel) : Block(QuoteLevel)
    {
        /// <summary>Larghezza indicata dal messaggio, in pixel.</summary>
        public double? Width { get; init; }
    }

    public readonly record struct CellBorder(double Width, int Color);

    /// <summary>Una cella: posizione nella griglia, contenuto (altri blocchi) e aspetto. Misure in pixel.</summary>
    public sealed record TableCell(IReadOnlyList<Block> Blocks, int Row, int Column, int RowSpan, int ColumnSpan)
    {
        public int? Background { get; init; }
        /// <summary>Sinistra, sopra, destra, sotto.</summary>
        public IReadOnlyList<CellBorder> Borders { get; init; } = new CellBorder[4];
        public IReadOnlyList<double> Padding { get; init; } = new double[4];
        public double? Width { get; init; }
        public double? WidthPercent { get; init; }
        public double Height { get; init; }
        public bool NoWrap { get; init; }
        /// <summary>Posizione in verticale: 0 sopra, 0,5 in mezzo, 1 sotto.</summary>
        public double Vertical { get; init; } = 0.5;
    }

    /// <summary>Tabella con le sue celle, come l'ha disegnata chi scrive (report, newsletter, firme).</summary>
    public sealed record TableBlock(IReadOnlyList<TableCell> Cells, int Rows, int Columns, int QuoteLevel) : Block(QuoteLevel)
    {
        public int? Background { get; init; }
        public IReadOnlyList<CellBorder> Borders { get; init; } = new CellBorder[4];
        /// <summary>Spazio tra le celle; <see cref="Collapsed"/>: celle attaccate con i bordi in comune.</summary>
        public double Spacing { get; init; }
        public bool Collapsed { get; init; }
        public double? Width { get; init; }
        public double? WidthPercent { get; init; }
    }

    /// <summary>
    /// Trasforma l'HTML delle email (da trattare come ostile) e il testo semplice in blocchi da disegnare: niente
    /// script, stili, moduli o contenuti esterni; i link restano solo se sono http, https o mailto.
    /// </summary>
    public static class Blocks
    {
        private const int MaxBlocks = 20_000;
        private const int MaxImageBytes = 8 * 1024 * 1024;

        private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
        {
            "script", "style", "head", "title", "meta", "link", "noscript", "template", "iframe", "frame", "frameset",
            "object", "embed", "applet", "svg", "math", "canvas", "audio", "video", "input", "select", "textarea",
            "button", "base",
        };

        private static readonly HashSet<string> BlockElements = new(StringComparer.OrdinalIgnoreCase)
        {
            "p", "div", "section", "article", "header", "footer", "main", "aside", "nav", "address", "center",
            "table", "tbody", "thead", "tfoot", "tr", "td", "th", "caption", "dl", "dt", "dd", "figure", "figcaption",
            "form", "fieldset", "details", "summary",
        };

        public static readonly Regex UrlPattern = new(@"\b(?:https?://|www\.)[^\s<>""']+[^\s<>""'.,;:!?)\]]", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>Link accettato così com'è, o null se non è http, https o mailto.</summary>
        public static string? SafeLink(string? href)
        {
            if (string.IsNullOrWhiteSpace(href)) return null;
            href = href.Trim();
            if (href.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) href = "https://" + href;
            if (!Uri.TryCreate(href, UriKind.Absolute, out var uri)) return null;
            return uri.Scheme is "http" or "https" or "mailto" ? uri.AbsoluteUri : null;
        }

        // ---- Testo semplice ------------------------------------------------------------------------------

        /// <summary>Testo semplice: paragrafi separati da righe vuote, citazioni con "&gt;", link riconosciuti.</summary>
        public static List<Block> FromText(string text)
        {
            var blocks = new List<Block>();
            var lines = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            var paragraph = new List<string>();
            int paragraphQuote = 0;

            void Flush()
            {
                if (paragraph.Count == 0) return;
                var joined = string.Join("\n", paragraph);
                blocks.Add(new Paragraph(LinkRuns(joined), BlockStyle.Paragraph, paragraphQuote));
                paragraph.Clear();
            }

            foreach (var raw in lines)
            {
                int level = 0;
                var line = raw;
                while (true)
                {
                    var trimmed = line.TrimStart(' ');
                    if (!trimmed.StartsWith('>')) break;
                    level++;
                    line = trimmed[1..];
                    if (line.StartsWith(' ')) line = line[1..];
                }
                if (line.Trim().Length == 0)
                {
                    Flush();
                    paragraphQuote = level;
                    continue;
                }
                if (level != paragraphQuote) { Flush(); paragraphQuote = level; }
                // "----- Messaggio originale -----" da solo: sotto comincia l'intestazione del messaggio di prima
                bool separator = OriginalMessage.IsMatch(line);
                if (separator) Flush();
                paragraph.Add(line.TrimEnd());
                if (separator) Flush();
                if (blocks.Count > MaxBlocks) break;
            }
            Flush();
            return MarkThread(blocks);
        }

        /// <summary>Testo con gli indirizzi web trasformati in link.</summary>
        public static List<Run> LinkRuns(string text, bool bold = false, bool italic = false)
        {
            var runs = new List<Run>();
            int last = 0;
            foreach (Match m in UrlPattern.Matches(text))
            {
                if (m.Index > last) runs.Add(new Run(text[last..m.Index], bold, italic));
                var link = SafeLink(m.Value);
                runs.Add(link == null ? new Run(m.Value, bold, italic) : new Run(m.Value, bold, italic, Link: link));
                last = m.Index + m.Length;
            }
            if (last < text.Length) runs.Add(new Run(text[last..], bold, italic));
            return runs;
        }

        // ---- HTML ----------------------------------------------------------------------------------------

        /// <summary>
        /// HTML → blocchi. <paramref name="embedded"/> dà i dati delle immagini allegate nominate con "cid:".
        /// </summary>
        public static List<Block> FromHtml(string html, Func<string, byte[]?>? embedded = null)
        {
            var parser = new HtmlParser(new HtmlParserOptions { IsScripting = false, IsEmbedded = false });
            var document = parser.ParseDocument(html.Length > 4_000_000 ? html[..4_000_000] : html);
            var builder = new Builder(embedded, new MailCss(document));
            if (document.Body != null) builder.Walk(document.Body, builder.BodyStyle(document.Body), 0);
            builder.Flush();
            return MarkThread(builder.Blocks);
        }

        // ---- Thread --------------------------------------------------------------------------------------

        private static readonly Regex HeaderStart = new(@"^\s*(Da|From|De|Von|Van|Mittente)\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex HeaderWhen = new(@"(^|\n)\s*(Inviato|Sent|Data|Date|Envoyé|Gesendet|Enviado)\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex HeaderLine = new(@"^\s*(A|To|Cc|Ccn|Bcc|Oggetto|Subject|Objet|Betreff|Asunto|Inviato|Sent|Data|Date|Envoyé|Gesendet|Enviado|Priorità|Importance|Importanza)\s*:", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Attribution = new(@"^\s*(Il giorno .{4,200} ha scritto:|On .{4,200} wrote:|Le .{4,200} a écrit\s*:|Am .{4,200} schrieb .{0,100}:|El .{4,200} escribió:)\s*$", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex OriginalMessage = new(@"^\s*-{2,}\s*(Original Message|Messaggio originale|Messaggio inoltrato|Forwarded message|Message d'origine|Ursprüngliche Nachricht|Mensaje original)\s*-{2,}\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>
        /// Dove comincia ogni messaggio precedente del thread: le righe "Da: … Inviato: … A: … Oggetto:" (Outlook),
        /// "Il giorno … ha scritto:" (Gmail, Apple Mail) e "----- Messaggio originale -----" diventano un'intestazione
        /// (<see cref="BlockStyle.ReplyHeader"/>) con una riga sopra, come in Outlook.
        /// </summary>
        public static List<Block> MarkThread(List<Block> blocks)
        {
            var result = new List<Block>(blocks.Count + 8);
            void Rule(int quote)
            {
                if (result.Count > 0 && result[^1] is not RuleBlock) result.Add(new RuleBlock(quote));
            }
            for (int i = 0; i < blocks.Count; i++)
            {
                var b = blocks[i];
                if (b is not Paragraph p || p.Style is not (BlockStyle.Paragraph or BlockStyle.Preformatted)) { result.Add(b); continue; }
                var text = p.PlainText;
                if (OriginalMessage.IsMatch(text)) { Rule(p.QuoteLevel); continue; }
                if (Attribution.IsMatch(text) && text.Length < 300)
                {
                    Rule(p.QuoteLevel);
                    result.Add(p with { Style = BlockStyle.ReplyHeader });
                    continue;
                }
                if (!HeaderStart.IsMatch(text)) { result.Add(b); continue; }
                // "Da:" seguito, nello stesso paragrafo o nei prossimi, da "Inviato:"/"Data:": è l'intestazione
                int end = i;
                bool when = HeaderWhen.IsMatch(text);
                while (end + 1 < blocks.Count && end - i < 6 && blocks[end + 1] is Paragraph next && HeaderLine.IsMatch(next.PlainText))
                {
                    end++;
                    when |= HeaderWhen.IsMatch(next.PlainText);
                }
                if (!when) { result.Add(b); continue; }
                Rule(p.QuoteLevel);
                for (int k = i; k <= end; k++) result.Add(((Paragraph)blocks[k]) with { Style = BlockStyle.ReplyHeader });
                i = end;
            }
            return result;
        }

        /// <summary>Tutti i blocchi, compresi quelli dentro le celle delle tabelle.</summary>
        public static IEnumerable<Block> Flatten(IEnumerable<Block> blocks)
        {
            foreach (var b in blocks)
            {
                yield return b;
                if (b is not TableBlock table) continue;
                foreach (var inner in table.Cells.SelectMany(c => Flatten(c.Blocks))) yield return inner;
            }
        }

        /// <summary>Una tabella come testo: una riga per riga con le celle separate da tabulazioni, o una cella dopo l'altra.</summary>
        private static void AppendTable(StringBuilder sb, TableBlock table)
        {
            foreach (var row in table.Cells.GroupBy(c => c.Row).OrderBy(g => g.Key))
            {
                var cells = row.OrderBy(c => c.Column).ToList();
                if (cells.All(c => c.Blocks.Count <= 1 && c.Blocks.All(b => b is Paragraph)))
                {
                    var line = string.Join("\t", cells.Select(c => Regex.Replace(ToPlainText(c.Blocks), @"\s+", " ").Trim())).TrimEnd();
                    if (line.Trim().Length > 0) sb.AppendLine(line);
                }
                else
                    foreach (var text in cells.Select(c => ToPlainText(c.Blocks)).Where(t => t.Length > 0)) sb.AppendLine(text).AppendLine();
            }
            sb.AppendLine();
        }

        /// <summary>Testo semplice di un HTML: per l'anteprima, la ricerca e le risposte.</summary>
        public static string ToPlainText(IEnumerable<Block> blocks)
        {
            var sb = new StringBuilder();
            foreach (var b in blocks)
            {
                switch (b)
                {
                    case Paragraph t:
                        if (t.Bullet != null) sb.Append(new string(' ', Math.Max(0, t.ListLevel - 1) * 2)).Append(t.Bullet).Append(' ');
                        sb.AppendLine(t.PlainText);
                        sb.AppendLine();
                        break;
                    case TableBlock table:
                        AppendTable(sb, table);
                        break;
                    case RuleBlock:
                        sb.AppendLine("----------");
                        break;
                    case ImageBlock i when i.Alt.Length > 0:
                        sb.AppendLine("[" + i.Alt + "]");
                        break;
                }
            }
            return Regex.Replace(sb.ToString(), @"\n{3,}", "\n\n").Trim();
        }

        /// <summary>Anteprima di una riga: spazi compressi, al massimo <paramref name="length"/> caratteri.</summary>
        public static string Preview(string text, int length = 200)
        {
            var collapsed = Regex.Replace(text, @"\s+", " ").Trim();
            return collapsed.Length <= length ? collapsed : collapsed[..length].TrimEnd() + "…";
        }

        private readonly record struct Style(bool Bold = false, bool Italic = false, bool Underline = false,
            bool Monospace = false, string? Link = null, bool Pre = false)
        {
            public int? Color { get; init; }
            public int? Background { get; init; }
            public double? Size { get; init; }
            public BlockAlign Align { get; init; }
        }

        private sealed class Builder
        {
            private readonly Func<string, byte[]?>? _embedded;
            private readonly List<Run> _runs = new();
            private BlockStyle _style = BlockStyle.Paragraph;
            private int _quote;
            private int _listLevel;
            private string? _bullet;
            private Stack<int> _listCounters = new();
            private BlockAlign _align;
            private readonly MailCss _css;
            private int _tableDepth, _cells;

            public Builder(Func<string, byte[]?>? embedded, MailCss css) { _embedded = embedded; _css = css; }

            public List<Block> Blocks { get; private set; } = new();

            /// <summary>Colore e carattere scritti sul &lt;body&gt;. Lo sfondo della pagina resta quello di DockPost.</summary>
            public Style BodyStyle(IElement body) =>
                Text(new Style { Color = MailCss.Color(body.GetAttribute("text")) }, _css.For(body)) with { Background = null };

            /// <summary>Lo stile del testo dopo le dichiarazioni di un elemento.</summary>
            private static Style Text(Style s, IReadOnlyList<KeyValuePair<string, string>> css)
            {
                foreach (var (name, value) in css)
                {
                    switch (name)
                    {
                        case "color": if (MailCss.Color(value) is { } c) s = s with { Color = c }; break;
                        case "font-size": if (MailCss.FontSize(value, s.Size) is { } size) s = s with { Size = size }; break;
                        case "font":
                            // "bold 7pt/9pt Arial": contano dimensione, grassetto e corsivo
                            foreach (var word in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                            {
                                if (word is "bold" or "bolder" or "600" or "700" or "800" or "900") s = s with { Bold = true };
                                else if (word is "italic" or "oblique") s = s with { Italic = true };
                                else if (MailCss.FontSize(word.Split('/')[0], s.Size) is { } both) { s = s with { Size = both }; break; }
                            }
                            break;
                        case "text-align": s = s with { Align = AlignOf(value) ?? s.Align }; break;
                        case "font-weight":
                            if (value is "bold" or "bolder" or "600" or "700" or "800" or "900") s = s with { Bold = true };
                            else if (value is "normal" or "400" or "300" or "lighter") s = s with { Bold = false };
                            break;
                        case "font-style": s = s with { Italic = value is "italic" or "oblique" }; break;
                        case "text-decoration" or "text-decoration-line": if (value.Contains("underline")) s = s with { Underline = true }; break;
                        case "background" or "background-color": if (MailCss.BackgroundColor(value) is { } back) s = s with { Background = back }; break;
                    }
                }
                return s;
            }

            private static BlockAlign? AlignOf(string? value) => value?.Trim().ToLowerInvariant() switch
            {
                "left" or "start" or "justify" => BlockAlign.Left, "center" or "middle" => BlockAlign.Center, "right" or "end" => BlockAlign.Right, _ => null,
            };

            public void Flush()
            {
                // spazi in eccesso all'inizio e alla fine del paragrafo
                while (_runs.Count > 0 && _runs[^1].Text.Trim().Length == 0 && !_runs[^1].Text.Contains('\n') ) _runs.RemoveAt(_runs.Count - 1);
                if (_runs.Count > 0 && Blocks.Count < MaxBlocks)
                {
                    var runs = Merge(_runs);
                    if (runs.Count > 0 && _style != BlockStyle.Preformatted)
                    {
                        runs[0] = runs[0] with { Text = runs[0].Text.TrimStart() };
                        runs[^1] = runs[^1] with { Text = runs[^1].Text.TrimEnd() };
                        runs.RemoveAll(r => r.Text.Length == 0);
                    }
                    if (runs.Count > 0)
                        Blocks.Add(new Paragraph(runs, _style, _quote, _listLevel, _bullet) { Align = _align });
                }
                _runs.Clear();
                _style = BlockStyle.Paragraph;
                _bullet = null;
                _align = BlockAlign.Default;
            }

            private static List<Run> Merge(List<Run> runs)
            {
                var merged = new List<Run>();
                foreach (var r in runs)
                {
                    if (merged.Count > 0 && merged[^1] with { Text = "" } == r with { Text = "" })
                        merged[^1] = merged[^1] with { Text = merged[^1].Text + r.Text };
                    else merged.Add(r);
                }
                return merged;
            }

            private void AddText(string text, Style s)
            {
                if (s.Pre)
                {
                    _style = BlockStyle.Preformatted;
                    _runs.Add(new Run(text, s.Bold, s.Italic, s.Underline, true, s.Link) { Color = s.Color, Background = s.Background, Size = s.Size });
                    return;
                }
                var collapsed = Regex.Replace(text, @"[\s ]+", m => m.Value.Contains(' ') ? " " : " ");
                if (collapsed.Length == 0) return;
                bool lastEndsSpace = _runs.Count == 0 || _runs[^1].Text.EndsWith(' ') || _runs[^1].Text.EndsWith('\n');
                if (lastEndsSpace && collapsed.StartsWith(' ')) collapsed = collapsed[1..];
                if (collapsed.Length == 0) return;
                _align = s.Align;
                if (s.Link == null)
                {
                    foreach (var run in LinkRuns(collapsed, s.Bold, s.Italic))
                        _runs.Add(run with { Underline = s.Underline, Monospace = s.Monospace, Color = run.Link == null ? s.Color : null, Background = s.Background, Size = s.Size });
                }
                else _runs.Add(new Run(collapsed, s.Bold, s.Italic, s.Underline, s.Monospace, s.Link) { Color = s.Color, Background = s.Background, Size = s.Size });
            }

            public void Walk(INode node, Style style, int depth)
            {
                if (depth > 200 || Blocks.Count >= MaxBlocks) return;
                foreach (var child in node.ChildNodes)
                {
                    switch (child)
                    {
                        case IText text:
                            AddText(text.Data, style);
                            break;
                        case IElement element:
                            Element(element, style, depth);
                            break;
                    }
                }
            }

            private void Element(IElement e, Style style, int depth)
            {
                var name = e.LocalName;
                if (Skipped.Contains(name)) return;
                if (e.GetAttribute("hidden") != null) return;
                var rules = _css.For(e);
                var css = string.Concat(rules.Select(r => r.Key + ":" + r.Value + ";")).Replace(" ", "");
                if (css.Contains("display:none") || css.Contains("visibility:hidden")) return;

                // un link non prende il colore del testo intorno, ma quello scritto apposta sì (i pulsanti)
                var s = name == "a" ? style with { Color = null } : style;
                if (name == "font")
                {
                    if (MailCss.Color(e.GetAttribute("color")) is { } fontColor) s = s with { Color = fontColor };
                    if (int.TryParse(e.GetAttribute("size"), out var fontSize) && fontSize is >= 1 and <= 7) s = s with { Size = HtmlFontSizes[fontSize - 1] };
                }
                if (name == "center") s = s with { Align = BlockAlign.Center };
                else if (name is "div" or "p" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6" && AlignOf(e.GetAttribute("align")) is { } align) s = s with { Align = align };
                s = Text(s, rules);

                switch (name)
                {
                    case "br":
                        AddText("\n", s with { Pre = true });
                        if (!style.Pre) _style = BlockStyle.Paragraph;
                        return;
                    case "hr":
                        Flush();
                        Blocks.Add(new RuleBlock(_quote));
                        return;
                    case "img":
                        Image(e, rules, s.Align);
                        return;
                    case "table":
                        Table(e, rules, style, s, depth);
                        return;
                    case "b" or "strong": Walk(e, s with { Bold = true }, depth + 1); return;
                    case "i" or "em" or "cite" or "var": Walk(e, s with { Italic = true }, depth + 1); return;
                    case "u" or "ins": Walk(e, s with { Underline = true }, depth + 1); return;
                    case "code" or "tt" or "kbd" or "samp": Walk(e, s with { Monospace = true }, depth + 1); return;
                    case "a":
                        Walk(e, s with { Link = SafeLink(e.GetAttribute("href")) ?? s.Link }, depth + 1);
                        return;
                    case "pre":
                        Flush();
                        Walk(e, s with { Pre = true }, depth + 1);
                        Flush();
                        return;
                    case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                        Flush();
                        Walk(e, s with { Bold = true }, depth + 1);
                        _style = name switch { "h1" => BlockStyle.Heading1, "h2" => BlockStyle.Heading2, _ => BlockStyle.Heading3 };
                        Flush();
                        return;
                    case "blockquote":
                        Flush();
                        _quote++;
                        Walk(e, s, depth + 1);
                        Flush();
                        _quote--;
                        return;
                    case "ul" or "ol":
                        Flush();
                        _listLevel++;
                        _listCounters.Push(0);
                        Walk(e, s, depth + 1);
                        Flush();
                        _listCounters.Pop();
                        _listLevel--;
                        return;
                    case "li":
                        Flush();
                        if (_listCounters.Count > 0)
                        {
                            int n = _listCounters.Pop() + 1;
                            _listCounters.Push(n);
                            bool ordered = e.ParentElement?.LocalName == "ol";
                            _bullet = ordered ? n + "." : (_listLevel % 2 == 1 ? "•" : "◦");
                        }
                        else _bullet = "•";
                        var bullet = _bullet;
                        Walk(e, s, depth + 1);
                        if (_runs.Count > 0) _bullet = bullet;
                        Flush();
                        return;
                }

                if (BlockElements.Contains(name))
                {
                    Flush();
                    // un riquadro colorato (titoli, avvisi): come una tabella di una cella sola, così lo sfondo copre tutta la larghezza
                    if (s.Background is { } box && s.Background != style.Background && box != 0xFFFFFF && _tableDepth < MaxTableDepth
                        && !TableParts.Contains(name) && e.TextContent.Length < 2000 && !string.IsNullOrWhiteSpace(e.TextContent))
                    {
                        var content = Inside(() => Walk(e, s with { Background = null }, depth + 1));
                        Blocks.Add(new TableBlock(new[] { new TableCell(content, 0, 0, 1, 1) { Background = box, Padding = PaddingOf(rules, 0), Borders = MailCss.Borders(rules, default) } }, 1, 1, _quote) { WidthPercent = 1 });
                        return;
                    }
                    // la riga sopra l'intestazione di un messaggio precedente (Outlook: border-top sul div)
                    if (Regex.IsMatch(css, @"border-top:(?!none|0[;a-z]|0$|hidden)[^;]*(solid|dotted|dashed|\d)") || css.Contains("border-top-style:solid"))
                        if (Blocks.Count > 0 && Blocks[^1] is not RuleBlock) Blocks.Add(new RuleBlock(_quote));
                    Walk(e, s, depth + 1);
                    Flush();
                    return;
                }
                Walk(e, s, depth + 1);
            }

            private const int MaxTableDepth = 10, MaxCells = 6000;
            private static readonly double[] HtmlFontSizes = { 10, 13, 16, 18, 24, 32, 48 };
            private static readonly HashSet<string> TableParts = new() { "tbody", "thead", "tfoot", "tr", "td", "th", "caption" };

            /// <summary>Raccoglie a parte i blocchi di una cella, senza mescolarli con il testo intorno.</summary>
            private List<Block> Inside(Action walk)
            {
                var (blocks, quote, level, counters) = (Blocks, _quote, _listLevel, _listCounters);
                (Blocks, _quote, _listLevel, _listCounters) = (new List<Block>(), 0, 0, new Stack<int>());
                _tableDepth++;
                walk();
                Flush();
                _tableDepth--;
                var inside = MarkThread(Blocks);
                (Blocks, _quote, _listLevel, _listCounters) = (blocks, quote, level, counters);
                return inside;
            }

            private static double[] PaddingOf(IReadOnlyList<KeyValuePair<string, string>> css, double start)
            {
                var p = new[] { start, start, start, start };
                foreach (var (name, value) in css)
                {
                    if (name == "padding") p = MailCss.Box(value) ?? p;
                    else if (name.StartsWith("padding-", StringComparison.Ordinal) && MailCss.Pixels(value) is { } v)
                    {
                        int i = Array.IndexOf(new[] { "padding-left", "padding-top", "padding-right", "padding-bottom" }, name);
                        if (i >= 0) p[i] = v;
                    }
                }
                return p.Select(v => Math.Clamp(v, 0, 80)).ToArray();
            }

            private static string? Last(IReadOnlyList<KeyValuePair<string, string>> css, string name) => css.LastOrDefault(c => c.Key == name).Value;

            private static int Span(string? value, int max) => int.TryParse(value, out var n) ? Math.Clamp(n, 1, Math.Max(1, max)) : 1;

            /// <summary>
            /// Una tabella. Quelle che servono solo a impilare il testo (una colonna, niente colori né bordi) restano
            /// paragrafi normali.
            /// </summary>
            private void Table(IElement e, IReadOnlyList<KeyValuePair<string, string>> css, Style outer, Style style, int depth)
            {
                Flush();
                var rows = new List<(IElement Row, IElement? Group)>();
                foreach (var child in e.Children)
                {
                    if (child.LocalName == "tr") rows.Add((child, null));
                    else if (child.LocalName is "thead" or "tbody" or "tfoot") rows.AddRange(child.Children.Where(c => c.LocalName == "tr").Select(c => (c, (IElement?)child)));
                    else if (child.LocalName == "caption") Element(child, style, depth + 1);
                }
                rows.RemoveAll(r => Last(_css.For(r.Row), "display") == "none");
                int count = rows.Sum(r => r.Row.Children.Length);
                bool attributeBorder = int.TryParse(e.GetAttribute("border"), out var b) && b > 0;
                bool collapsed = Last(css, "border-collapse") == "collapse";
                double spacing = collapsed ? 0 : MailCss.Pixels(Last(css, "border-spacing")?.Split(' ')[0]) ?? MailCss.Pixels(e.GetAttribute("cellspacing")) ?? 2;
                double padding = MailCss.Pixels(e.GetAttribute("cellpadding")) ?? 1;
                int? tableBack = style.Background != outer.Background ? style.Background : MailCss.Color(e.GetAttribute("bgcolor"));
                var tableBorders = MailCss.Borders(css, attributeBorder ? new CellBorder(b, 0x808080) : default);

                // l'allineamento di "table" sposta la tabella, non il testo nelle celle
                var inherited = style with { Background = null, Align = Last(css, "text-align") != null ? style.Align : BlockAlign.Default };
                var cells = new List<(IElement Element, IReadOnlyList<KeyValuePair<string, string>> Css, TableCell Cell, Style Style)>();
                var taken = new HashSet<(int, int)>();
                int columns = 0;
                bool visual = tableBack is { } tb && tb != 0xFFFFFF || tableBorders.Any(x => x.Width > 0);
                if (_tableDepth < MaxTableDepth && _cells + count <= MaxCells)
                {
                    for (int r = 0; r < rows.Count; r++)
                    {
                        var (row, group) = rows[r];
                        var rowCss = _css.For(row);
                        var rowStyle = Text((group == null ? inherited : Text(inherited, _css.For(group))) with { Background = null }, rowCss);
                        rowStyle = rowStyle with { Align = AlignOf(row.GetAttribute("align")) ?? rowStyle.Align };
                        int? rowBack = rowStyle.Background ?? MailCss.Color(row.GetAttribute("bgcolor")) ?? MailCss.Color(group?.GetAttribute("bgcolor"));
                        double rowHeight = MailCss.Pixels(Last(rowCss, "height") ?? row.GetAttribute("height")) ?? 0;
                        int column = 0;
                        foreach (var cell in row.Children.Where(c => c.LocalName is "td" or "th"))
                        {
                            var own = _css.For(cell);
                            if (Last(own, "display") == "none") continue;
                            while (taken.Contains((r, column))) column++;
                            if (column >= 200) break;
                            int across = Span(cell.GetAttribute("colspan"), 200 - column), down = Span(cell.GetAttribute("rowspan"), rows.Count - r);
                            for (int y = 0; y < down; y++) for (int x = 0; x < across; x++) taken.Add((r + y, column + x));
                            var s = rowStyle with { Background = null };
                            if (cell.LocalName == "th") s = s with { Bold = true, Align = s.Align == BlockAlign.Default ? BlockAlign.Center : s.Align };
                            s = Text(s with { Align = AlignOf(cell.GetAttribute("align")) ?? s.Align }, own);
                            int? back = s.Background ?? MailCss.Color(cell.GetAttribute("bgcolor")) ?? rowBack;
                            var width = Last(own, "width") ?? cell.GetAttribute("width");
                            var built = new TableCell(Array.Empty<Block>(), r, column, down, across)
                            {
                                Background = back,
                                Borders = MailCss.Borders(own, attributeBorder ? new CellBorder(1, 0x808080) : default),
                                Padding = PaddingOf(own, padding),
                                Width = MailCss.Pixels(width) is > 0 and var w ? w : null,
                                WidthPercent = MailCss.Percent(width),
                                Height = Math.Min(1000, MailCss.Pixels(Last(own, "height") ?? cell.GetAttribute("height")) ?? rowHeight),
                                NoWrap = cell.HasAttribute("nowrap") || Last(own, "white-space") == "nowrap",
                                Vertical = (Last(own, "vertical-align") ?? cell.GetAttribute("valign") ?? row.GetAttribute("valign") ?? "").ToLowerInvariant() switch
                                {
                                    "top" or "text-top" or "baseline" => 0, "bottom" or "text-bottom" => 1, _ => 0.5,
                                },
                            };
                            visual |= back is { } bk && bk != 0xFFFFFF || built.Borders.Any(x => x.Width > 0);
                            cells.Add((cell, own, built, s with { Background = null }));
                            column += across;
                            columns = Math.Max(columns, column);
                        }
                    }
                }

                if (cells.Count == 0 || columns <= 1 && !visual)
                {
                    Walk(e, style, depth + 1);
                    Flush();
                    return;
                }

                _cells += cells.Count;
                var done = cells.Select(c => c.Cell with { Blocks = Inside(() => Walk(c.Element, c.Style, depth + 3)) }).ToList();
                if (!visual && done.All(c => c.Blocks.Count == 0)) return;
                var tableWidth = Last(css, "width") ?? e.GetAttribute("width");
                Blocks.Add(new TableBlock(done, rows.Count, columns, _quote)
                {
                    Background = tableBack, Borders = tableBorders, Spacing = Math.Clamp(spacing, 0, 40), Collapsed = collapsed,
                    Width = MailCss.Pixels(tableWidth) is > 0 and var tw ? tw : null,
                    WidthPercent = MailCss.Percent(tableWidth),
                    Align = AlignOf(e.GetAttribute("align"))
                            ?? (Regex.IsMatch(string.Concat(css.Where(c => c.Key.StartsWith("margin", StringComparison.Ordinal)).Select(c => c.Value + " ")), @"\bauto\b") ? BlockAlign.Center : outer.Align),
                });
            }

            private void Image(IElement e, IReadOnlyList<KeyValuePair<string, string>> css, BlockAlign align)
            {
                double? shown = MailCss.Pixels(Last(css, "width") ?? e.GetAttribute("width")) is > 2 and var px ? px : null;
                var src = (e.GetAttribute("src") ?? "").Trim();
                var alt = (e.GetAttribute("alt") ?? "").Trim();
                // i pixel spia (1×1) non si mostrano nemmeno come segnaposto
                if (int.TryParse(e.GetAttribute("width"), out var w) && w <= 2) return;
                if (int.TryParse(e.GetAttribute("height"), out var h) && h <= 2) return;

                if (src.StartsWith("cid:", StringComparison.OrdinalIgnoreCase))
                {
                    var data = _embedded?.Invoke(src[4..].Trim('<', '>'));
                    if (data != null && data.Length <= MaxImageBytes) { Flush(); Blocks.Add(new ImageBlock(data, null, alt, _quote) { Width = shown, Align = align }); }
                    else if (alt.Length > 0) AddText("[" + alt + "]", new Style(Italic: true));
                    return;
                }
                if (src.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = src.IndexOf(',');
                    if (comma > 0 && src[..comma].EndsWith(";base64", StringComparison.OrdinalIgnoreCase) && src.Length - comma < MaxImageBytes * 4 / 3)
                    {
                        try
                        {
                            var data = Convert.FromBase64String(src[(comma + 1)..]);
                            Flush();
                            Blocks.Add(new ImageBlock(data, null, alt, _quote) { Width = shown, Align = align });
                        }
                        catch (FormatException) { /* immagine rovinata: si salta */ }
                    }
                    return;
                }
                if (SafeLink(src) is { } remote && remote.StartsWith("http", StringComparison.OrdinalIgnoreCase))
                {
                    Flush();
                    Blocks.Add(new ImageBlock(null, remote, alt, _quote) { Width = shown, Align = align });
                }
            }
        }
    }
}

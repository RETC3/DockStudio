using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Avalonia.Media;

namespace DockPost.Editor
{
    /// <summary>
    /// Incolla l'HTML copiato da una mail o da una pagina (formato "HTML Format" di Windows) come documento
    /// dell'editor: caratteri, dimensioni, colori, grassetto, link, allineamento, elenchi e immagini. Una tabella
    /// con il logo in una cella e il testo nell'altra diventa "immagine con il testo accanto", con la riga verticale
    /// se c'era. Niente script né stili esterni: si prende solo quello che l'editor sa fare.
    /// </summary>
    public static class HtmlPaste
    {
        private const int MaxImageBytes = 8 * 1024 * 1024;
        private const int MaxParas = 2000;

        private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
        {
            "script", "style", "head", "title", "meta", "link", "noscript", "template", "iframe", "frame", "frameset",
            "object", "embed", "applet", "svg", "math", "canvas", "audio", "video", "input", "select", "textarea", "button", "base",
        };

        private static readonly HashSet<string> BlockTags = new(StringComparer.OrdinalIgnoreCase)
        {
            "p", "div", "section", "article", "header", "footer", "main", "aside", "nav", "address", "center", "blockquote",
            "h1", "h2", "h3", "h4", "h5", "h6", "pre", "ul", "ol", "li", "dl", "dt", "dd", "figure", "figcaption", "table",
            "tbody", "thead", "tfoot", "tr", "td", "th", "caption", "form", "fieldset", "details", "summary",
        };

        /// <summary>L'HTML dentro il formato degli appunti di Windows (intestazione con StartHTML/EndHTML), e la pagina d'origine.</summary>
        public static string FromClipboard(byte[] data, out string? sourceUrl)
        {
            var text = Encoding.UTF8.GetString(data).TrimEnd('\0');
            sourceUrl = Regex.Match(text, @"^SourceURL:(.+)$", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value.Trim() : null;
            int Offset(string name) => Regex.Match(text, "^" + name + @":(-?\d+)", RegexOptions.Multiline) is { Success: true } x
                && int.TryParse(x.Groups[1].Value, out var v) ? v : -1;
            int start = Offset("StartHTML"), end = Offset("EndHTML");
            if (start < 0) start = Offset("StartFragment");
            if (end < 0 || end > data.Length) end = data.Length;
            // gli indici contano i byte UTF-8, non i caratteri
            if (start >= 0 && start < end && end <= data.Length) return Encoding.UTF8.GetString(data, start, end - start);
            int tag = text.IndexOf('<');
            return tag >= 0 ? text[tag..] : text;
        }

        /// <summary>Converte l'HTML, scaricando o leggendo le immagini che usa.</summary>
        public static async Task<RichDocument> ToDocumentAsync(string html, string? sourceUrl, CancellationToken cancel)
        {
            var dom = new HtmlParser().ParseDocument(html);
            var images = new Dictionary<string, (byte[] Data, string Type, string Name)>();
            foreach (var img in dom.QuerySelectorAll("img"))
            {
                var src = img.GetAttribute("src");
                if (string.IsNullOrWhiteSpace(src) || images.ContainsKey(src)) continue;
                if (await LoadImageAsync(src, sourceUrl, cancel) is { } loaded) images[src] = loaded;
            }
            return Convert(dom, images);
        }

        /// <summary>Converte l'HTML con le immagini già lette (chiave: il valore di src).</summary>
        public static RichDocument ToDocument(string html, IReadOnlyDictionary<string, (byte[] Data, string Type, string Name)> images) =>
            Convert(new HtmlParser().ParseDocument(html), images);

        // ---- Immagini ------------------------------------------------------------------------------------

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };

        private static async Task<(byte[] Data, string Type, string Name)?> LoadImageAsync(string src, string? sourceUrl, CancellationToken cancel)
        {
            try
            {
                src = src.Trim();
                byte[]? data = null;
                string name = "immagine";
                if (src.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
                {
                    int comma = src.IndexOf(',');
                    if (comma < 0 || !src[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase)) return null;
                    data = System.Convert.FromBase64String(src[(comma + 1)..]);
                }
                else if (Uri.TryCreate(src, UriKind.Absolute, out var uri) || (sourceUrl != null && Uri.TryCreate(new Uri(sourceUrl), src, out uri)))
                {
                    name = Path.GetFileName(uri.IsFile ? uri.LocalPath : uri.AbsolutePath);
                    if (uri.IsFile)
                    {
                        // Outlook e Word mettono le immagini copiate in file temporanei
                        var info = new FileInfo(uri.LocalPath);
                        if (!info.Exists || info.Length > MaxImageBytes) return null;
                        data = await File.ReadAllBytesAsync(info.FullName, cancel);
                    }
                    else if (uri.Scheme is "http" or "https")
                    {
                        using var response = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancel);
                        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxImageBytes) return null;
                        await using var stream = await response.Content.ReadAsStreamAsync(cancel);
                        using var ms = new MemoryStream();
                        var buffer = new byte[81920];
                        int read;
                        while ((read = await stream.ReadAsync(buffer, cancel)) > 0)
                        {
                            ms.Write(buffer, 0, read);
                            if (ms.Length > MaxImageBytes) return null;
                        }
                        data = ms.ToArray();
                    }
                }
                if (data == null || data.Length == 0 || data.Length > MaxImageBytes || ImageType(data) is not { } type) return null;
                var ext = type.Split('/')[1].Replace("jpeg", "jpg");
                if (string.IsNullOrWhiteSpace(name) || !name.Contains('.')) name = "immagine." + ext;
                return (data, type, name);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
            {
                return null;
            }
        }

        /// <summary>Tipo dell'immagine dai primi byte, o null se non è un'immagine che si sa mostrare.</summary>
        public static string? ImageType(byte[] d)
        {
            if (d.Length > 8 && d[0] == 0x89 && d[1] == 'P' && d[2] == 'N' && d[3] == 'G') return "image/png";
            if (d.Length > 3 && d[0] == 0xFF && d[1] == 0xD8 && d[2] == 0xFF) return "image/jpeg";
            if (d.Length > 6 && d[0] == 'G' && d[1] == 'I' && d[2] == 'F') return "image/gif";
            if (d.Length > 2 && d[0] == 'B' && d[1] == 'M') return "image/bmp";
            if (d.Length > 12 && d[0] == 'R' && d[1] == 'I' && d[2] == 'F' && d[3] == 'F' && d[8] == 'W' && d[9] == 'E' && d[10] == 'B' && d[11] == 'P') return "image/webp";
            return null;
        }

        // ---- Conversione ---------------------------------------------------------------------------------

        private readonly record struct Ctx(RunStyle Style, TextAlignment Align, ListKind List, int Indent, bool Beside, int ListDepth);

        private sealed class Builder
        {
            public readonly List<Para> Paras = new();
            public Para? Current;
            public IReadOnlyDictionary<string, (byte[] Data, string Type, string Name)> Images = null!;

            public void End() => Current = null;

            public Para Open(Ctx ctx)
            {
                if (Current != null) return Current;
                Current = new Para { Align = ctx.Align, List = ctx.List, Indent = ctx.Indent, Beside = ctx.Beside };
                Paras.Add(Current);
                return Current;
            }

            /// <summary>Riga vuota (br su una riga senza testo, o paragrafo con solo spazi).</summary>
            public void Blank(Ctx ctx)
            {
                if (Current == null) { Open(ctx); }
                End();
            }
        }

        private static RichDocument Convert(IDocument dom, IReadOnlyDictionary<string, (byte[] Data, string Type, string Name)> images)
        {
            var b = new Builder { Images = images };
            var root = (INode?)dom.Body ?? dom.DocumentElement;
            if (root != null) Walk(root, new Ctx(default, TextAlignment.Left, ListKind.None, 0, false, 0), b);
            var paras = b.Paras.Take(MaxParas).ToList();
            foreach (var p in paras)
            {
                if (p.Image != null) { p.Runs = new() { new Run("", default) }; continue; }
                // spazi all'inizio e alla fine della riga, e righe fatte solo di spazi: come le mostra il browser
                if (p.Runs.Count > 0) p.Runs[0].Text = p.Runs[0].Text.TrimStart(' ');
                if (p.Runs.Count > 0) p.Runs[^1].Text = p.Runs[^1].Text.TrimEnd(' ');
                if (p.Runs.All(r => r.Text.Replace('\u00A0', ' ').Trim().Length == 0)) p.Runs = new() { new Run("", p.Runs.FirstOrDefault()?.Style ?? default) };
                foreach (var r in p.Runs) r.Text = r.Text.Replace('\u00A0', ' ');
                p.Normalize();
            }
            // niente righe vuote in cima e in fondo
            while (paras.Count > 0 && paras[0] is { Image: null, Length: 0 }) paras.RemoveAt(0);
            while (paras.Count > 0 && paras[^1] is { Image: null, Length: 0 }) paras.RemoveAt(paras.Count - 1);
            // un'immagine accanto al testo ha sempre almeno un paragrafo accanto
            for (int i = 0; i < paras.Count; i++)
                if (paras[i].ImageBeside && (i + 1 >= paras.Count || !paras[i + 1].Beside)) paras[i].ImageBeside = paras[i].BesideRule = false;
            return RichDocument.FromParas(paras);
        }

        private static void Walk(INode node, Ctx ctx, Builder b)
        {
            if (b.Paras.Count > MaxParas) return;
            if (node is IText text)
            {
                var value = Regex.Replace(text.Data, "[ \t\r\n\f]+", " ");
                if (value.Length == 0) return;
                if (b.Current == null && value.Trim(' ').Length == 0) return; // spazi tra un blocco e l'altro
                var para = b.Open(ctx);
                para.Runs.Add(new Run(value, ctx.Style));
                return;
            }
            if (node is not IElement el)
            {
                foreach (var child in node.ChildNodes) Walk(child, ctx, b);
                return;
            }
            var tag = el.LocalName;
            if (Skipped.Contains(tag)) return;
            var css = Css(el.GetAttribute("style"));
            if (css.TryGetValue("display", out var display) && display.Trim() == "none") return;

            switch (tag)
            {
                case "br":
                    if (b.Current == null) b.Blank(ctx); else b.End();
                    return;
                case "hr":
                    b.End();
                    return;
                case "img":
                    AddImage(el, css, ctx, b, beside: false, rule: false);
                    return;
                case "table":
                    Table(el, ctx, b);
                    return;
            }

            ctx = ctx with { Style = StyleOf(el, tag, css, ctx.Style) };
            bool block = BlockTags.Contains(tag);
            if (block)
            {
                b.End();
                if (Align(el, css) is { } align) ctx = ctx with { Align = align };
                if (tag is "ul" or "ol")
                    ctx = ctx with { List = tag == "ul" ? ListKind.Bullet : ListKind.Number, ListDepth = ctx.ListDepth + 1, Indent = ctx.ListDepth > 0 ? ctx.Indent + 1 : ctx.Indent };
                else if (tag == "blockquote") ctx = ctx with { Indent = ctx.Indent + 1 };
                else if (tag != "li") ctx = ctx with { List = ListKind.None };
            }
            foreach (var child in el.ChildNodes) Walk(child, ctx, b);
            if (block) b.End();
        }

        private static void AddImage(IElement el, Dictionary<string, string> css, Ctx ctx, Builder b, bool beside, bool rule)
        {
            var src = el.GetAttribute("src");
            if (src == null || !b.Images.TryGetValue(src, out var img))
            {
                // immagine che non si è potuta leggere: resta il testo alternativo, se c'è
                var alt = el.GetAttribute("alt");
                if (!string.IsNullOrWhiteSpace(alt) && !beside) b.Open(ctx).Runs.Add(new Run(alt, ctx.Style));
                return;
            }
            b.End();
            double? width = Px(el.GetAttribute("width")) ?? (css.TryGetValue("width", out var w) ? Px(w) : null);
            b.Paras.Add(new Para
            {
                Image = img.Data, ImageType = img.Type, ImageName = img.Name, ImageWidth = width is > 0 ? Math.Round(width.Value) : null,
                Align = ctx.Align, Beside = false, ImageBeside = beside, BesideRule = beside && rule,
            });
            b.End();
        }

        /// <summary>
        /// Le tabelle delle firme: logo in una cella e testo in un'altra diventano "immagine con il testo accanto";
        /// le altre si leggono cella per cella, riga per riga.
        /// </summary>
        private static void Table(IElement table, Ctx ctx, Builder b)
        {
            b.End();
            ctx = ctx with { Style = StyleOf(table, "table", Css(table.GetAttribute("style")), ctx.Style) };
            var rows = table.QuerySelectorAll("tr").Where(r => r.Closest("table") == table).ToList();
            foreach (var row in rows)
            {
                var cells = row.Children.Where(c => c.LocalName is "td" or "th").ToList();
                var rowCtx = ctx with { Style = StyleOf(row, "tr", Css(row.GetAttribute("style")), ctx.Style) };
                int imageCell = cells.FindIndex(c => HasImage(c, b) && !HasText(c));
                int textCell = imageCell < 0 ? -1 : cells.FindIndex(imageCell + 1, c => HasText(c));
                if (imageCell >= 0 && textCell > imageCell && !rowCtx.Beside)
                {
                    // riga verticale: bordo della cella del logo, di quella del testo o di una cella sottile in mezzo
                    bool rule = HasBorder(cells[imageCell], "right") || HasBorder(cells[textCell], "left")
                        || cells.Skip(imageCell + 1).Take(textCell - imageCell - 1).Any(c => !HasText(c) && (HasBorder(c, "left") || HasBorder(c, "right") || IsBar(c)));
                    var img = cells[imageCell].QuerySelectorAll("img").First(i => i.GetAttribute("src") is { } s && b.Images.ContainsKey(s));
                    AddImage(img, Css(img.GetAttribute("style")), rowCtx, b, beside: true, rule: rule);
                    var besideCtx = rowCtx with { Beside = true, Align = TextAlignment.Left };
                    for (int i = textCell; i < cells.Count; i++)
                    {
                        Walk(cells[i], CellCtx(cells[i], besideCtx), b);
                        b.End();
                    }
                    continue;
                }
                foreach (var cell in cells)
                {
                    Walk(cell, CellCtx(cell, rowCtx), b);
                    b.End();
                }
            }
        }

        private static Ctx CellCtx(IElement cell, Ctx ctx)
        {
            var css = Css(cell.GetAttribute("style"));
            ctx = ctx with { Style = StyleOf(cell, "td", css, ctx.Style) };
            return Align(cell, css) is { } a ? ctx with { Align = a } : ctx;
        }

        private static bool HasImage(IElement cell, Builder b) =>
            cell.QuerySelectorAll("img").Any(i => i.GetAttribute("src") is { } s && b.Images.ContainsKey(s));

        private static bool HasText(IElement cell) => cell.TextContent.Replace('\u00A0', ' ').Trim().Length > 0;

        private static bool HasBorder(IElement cell, string side)
        {
            var css = Css(cell.GetAttribute("style"));
            foreach (var key in new[] { "border-" + side, "border-" + side + "-style", "border" })
                if (css.TryGetValue(key, out var v) && !v.Contains("none") && !Regex.IsMatch(v, @"(^|\s)0(px|pt)?(\s|$)") && !v.Contains("hidden")) return true;
            return false;
        }

        /// <summary>Cella stretta e vuota con lo sfondo colorato: la riga verticale fatta come cella.</summary>
        private static bool IsBar(IElement cell)
        {
            var css = Css(cell.GetAttribute("style"));
            bool colored = css.ContainsKey("background-color") || css.ContainsKey("background") || cell.HasAttribute("bgcolor");
            double? width = Px(cell.GetAttribute("width")) ?? (css.TryGetValue("width", out var w) ? Px(w) : null);
            return colored && width is > 0 and <= 4;
        }

        // ---- Stile ---------------------------------------------------------------------------------------

        private static Dictionary<string, string> Css(string? style)
        {
            var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(style)) return result;
            foreach (var part in style.Split(';'))
            {
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                var value = part[(colon + 1)..].Replace("!important", "").Trim();
                result[part[..colon].Trim()] = value;
            }
            return result;
        }

        private static TextAlignment? Align(IElement el, Dictionary<string, string> css)
        {
            var value = css.TryGetValue("text-align", out var v) ? v : el.GetAttribute("align");
            return value?.Trim().ToLowerInvariant() switch
            {
                "center" => TextAlignment.Center,
                "right" => TextAlignment.Right,
                "justify" => TextAlignment.Justify,
                "left" => TextAlignment.Left,
                _ => null,
            };
        }

        private static readonly double[] FontSizes = { 7.5, 10, 12, 13.5, 18, 24, 36 };

        private static RunStyle StyleOf(IElement el, string tag, Dictionary<string, string> css, RunStyle s)
        {
            switch (tag)
            {
                case "b": case "strong": s = s with { Bold = true }; break;
                case "i": case "em": case "cite": s = s with { Italic = true }; break;
                case "u": case "ins": s = s with { Underline = true }; break;
                case "s": case "strike": case "del": s = s with { Strike = true }; break;
                case "h1": s = s with { Bold = true, Size = 18 }; break;
                case "h2": s = s with { Bold = true, Size = 15 }; break;
                case "h3": case "h4": case "h5": case "h6": s = s with { Bold = true }; break;
                case "a":
                    if (Engine.Blocks.SafeLink(el.GetAttribute("href")) is { } link)
                        s = s with { Link = link, Underline = true, Color = Color.Parse("#1A5FB4") };
                    break;
                case "font":
                    if (ParseColor(el.GetAttribute("color")) is { } fc) s = s with { Color = fc };
                    if (FontName(el.GetAttribute("face")) is { } face) s = s with { Font = face };
                    if (int.TryParse(el.GetAttribute("size"), out var size) && size is >= 1 and <= 7) s = s with { Size = FontSizes[size - 1] };
                    break;
            }
            if (css.TryGetValue("font-weight", out var weight))
                s = s with { Bold = weight.Trim() is "bold" or "bolder" || (int.TryParse(weight.Trim(), out var n) && n >= 600) };
            if (css.TryGetValue("font-style", out var style)) s = s with { Italic = style.Contains("italic") || style.Contains("oblique") };
            if (css.TryGetValue("text-decoration", out var deco) || css.TryGetValue("text-decoration-line", out deco))
                s = s with { Underline = deco.Contains("underline"), Strike = deco.Contains("line-through") };
            if (css.TryGetValue("color", out var color) && ParseColor(color) is { } c) s = s with { Color = c };
            if (css.TryGetValue("font-family", out var family) && FontName(family) is { } font) s = s with { Font = font };
            if (css.TryGetValue("font-size", out var fontSize) && Points(fontSize) is { } pt) s = s with { Size = pt };
            if (css.TryGetValue("font", out var shorthand))
            {
                // "bold 12px Arial": la dimensione e poi il carattere
                var m = Regex.Match(shorthand, @"([\d.]+(?:px|pt))(?:/[\d.a-z%]+)?\s+(.+)$");
                if (m.Success)
                {
                    if (Points(m.Groups[1].Value) is { } p) s = s with { Size = p };
                    if (FontName(m.Groups[2].Value) is { } f) s = s with { Font = f };
                }
                if (shorthand.Contains("bold")) s = s with { Bold = true };
                if (shorthand.Contains("italic")) s = s with { Italic = true };
            }
            // lo sfondo solo sulle parti di testo: quello di celle e blocchi è l'impaginazione della mail
            if (tag is "span" or "mark" or "font" or "b" or "strong" or "i" or "em" or "u" or "a")
            {
                var bg = css.TryGetValue("background-color", out var v) ? v : tag == "mark" ? "yellow" : null;
                if (ParseColor(bg) is { } h && !(h.R > 245 && h.G > 245 && h.B > 245)) s = s with { Highlight = h };
            }
            return s;
        }

        private static string? FontName(string? family)
        {
            if (string.IsNullOrWhiteSpace(family)) return null;
            foreach (var part in family.Split(','))
            {
                var name = part.Trim().Trim('"', '\'').Trim();
                if (name.Length == 0 || name.Equals("inherit", StringComparison.OrdinalIgnoreCase)) continue;
                if (name is "serif" or "sans-serif" or "monospace" or "cursive" or "fantasy" or "system-ui" or "-apple-system") return null;
                return name;
            }
            return null;
        }

        /// <summary>Dimensione del carattere in punti (pt, px, em rispetto a 11 pt, o le parole di CSS).</summary>
        private static double? Points(string value)
        {
            value = value.Trim().ToLowerInvariant();
            var m = Regex.Match(value, @"^([\d.]+)\s*(pt|px|em|rem|%)?$");
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0)
            {
                double pt = m.Groups[2].Value switch { "px" or "" => n * 0.75, "em" or "rem" => n * 11, "%" => n / 100 * 11, _ => n };
                return pt is >= 4 and <= 96 ? Math.Round(pt * 2) / 2 : null;
            }
            return value switch
            {
                "xx-small" => 7.5, "x-small" => 7.5, "small" => 10, "medium" => 12, "large" => 13.5, "x-large" => 18, "xx-large" => 24,
                _ => null,
            };
        }

        private static double? Px(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var m = Regex.Match(value.Trim(), @"^([\d.]+)\s*(px|pt)?$", RegexOptions.IgnoreCase);
            if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
            return m.Groups[2].Value.Equals("pt", StringComparison.OrdinalIgnoreCase) ? n / 0.75 : n;
        }

        private static Color? ParseColor(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim();
            var m = Regex.Match(value, @"^rgba?\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*(?:,\s*([\d.]+)\s*)?\)$", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                if (m.Groups[4].Success && double.TryParse(m.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var a) && a < 0.5) return null;
                return Color.FromRgb((byte)Math.Min(255, int.Parse(m.Groups[1].Value)), (byte)Math.Min(255, int.Parse(m.Groups[2].Value)), (byte)Math.Min(255, int.Parse(m.Groups[3].Value)));
            }
            if (value.Equals("transparent", StringComparison.OrdinalIgnoreCase) || value.StartsWith("var(", StringComparison.Ordinal)) return null;
            if (Regex.IsMatch(value, "^[0-9a-fA-F]{6}$")) value = "#" + value; // bgcolor senza #
            return Color.TryParse(value, out var c) ? Color.FromRgb(c.R, c.G, c.B) : null;
        }
    }
}

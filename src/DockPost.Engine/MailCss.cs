using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using AngleSharp.Dom;

namespace DockPost.Engine
{
    /// <summary>
    /// Il poco CSS che serve per leggere un'email come l'ha pensata chi l'ha scritta: regole dei blocchi &lt;style&gt; e
    /// attributi style, ridotte a coppie nome-valore. Niente viene caricato da fuori e niente si esegue.
    /// </summary>
    internal sealed class MailCss
    {
        private const int MaxRules = 1500;
        private static readonly IReadOnlyList<KeyValuePair<string, string>> None = Array.Empty<KeyValuePair<string, string>>();
        private readonly Dictionary<IElement, List<(int Weight, List<KeyValuePair<string, string>> Items)>> _sheet = new();

        public MailCss(IDocument document)
        {
            int count = 0;
            foreach (var style in document.QuerySelectorAll("style"))
            {
                foreach (var (selectors, items) in Rules(style.TextContent))
                {
                    foreach (var raw in selectors.Split(','))
                    {
                        var selector = raw.Trim();
                        // ":hover" e simili non riguardano la lettura
                        if (selector.Length == 0 || selector.Contains(':') || ++count > MaxRules) continue;
                        try
                        {
                            int weight = selector.Count(c => c == '#') * 100 + selector.Count(c => c is '.' or '[') * 10
                                         + Regex.Matches(selector, @"(^|[\s>+~])[a-zA-Z]").Count;
                            foreach (var e in document.QuerySelectorAll(selector))
                            {
                                if (!_sheet.TryGetValue(e, out var list)) _sheet[e] = list = new();
                                list.Add((weight, items));
                            }
                        }
                        catch (DomException) { /* selettore non valido: si salta */ }
                    }
                }
            }
        }

        /// <summary>Le dichiarazioni di un elemento, dalla meno alla più importante.</summary>
        public IReadOnlyList<KeyValuePair<string, string>> For(IElement e)
        {
            var inline = e.GetAttribute("style");
            bool has = _sheet.TryGetValue(e, out var rules);
            if (!has && string.IsNullOrEmpty(inline)) return None;
            var all = new List<KeyValuePair<string, string>>();
            if (has) foreach (var r in rules!.OrderBy(r => r.Weight)) all.AddRange(r.Items);
            if (!string.IsNullOrEmpty(inline)) all.AddRange(Declarations(inline));
            return all;
        }

        private static IEnumerable<(string Selectors, List<KeyValuePair<string, string>> Items)> Rules(string css)
        {
            css = Regex.Replace(css, @"/\*.*?\*/", " ", RegexOptions.Singleline).Replace("<!--", " ").Replace("-->", " ");
            int i = 0;
            while (i < css.Length)
            {
                int open = css.IndexOf('{', i);
                if (open < 0) yield break;
                var head = css[i..open].Trim();
                if (head.StartsWith('@'))
                {
                    // "@import ...;" finisce prima della regola che segue
                    int semi = head.IndexOf(';');
                    if (semi >= 0) { i = css.IndexOf(';', i) + 1; continue; }
                    // @media, @font-face…: si salta tutto il blocco
                    int depth = 1, k = open + 1;
                    for (; k < css.Length && depth > 0; k++) depth += css[k] == '{' ? 1 : css[k] == '}' ? -1 : 0;
                    i = k;
                    continue;
                }
                int close = css.IndexOf('}', open);
                if (close < 0) close = css.Length;
                yield return (head, Declarations(css[(open + 1)..close]));
                i = close + 1;
            }
        }

        private static List<KeyValuePair<string, string>> Declarations(string css)
        {
            var list = new List<KeyValuePair<string, string>>();
            foreach (var part in css.Split(';'))
            {
                int colon = part.IndexOf(':');
                if (colon <= 0) continue;
                var value = part[(colon + 1)..].Replace("!important", "", StringComparison.OrdinalIgnoreCase).Trim().ToLowerInvariant();
                if (value.Length > 0) list.Add(new(part[..colon].Trim().ToLowerInvariant(), value));
            }
            return list;
        }

        // ---- Valori --------------------------------------------------------------------------------------

        /// <summary>Colore come 0xRRGGBB; null se manca, non si capisce o è trasparente.</summary>
        public static int? Color(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            value = value.Trim().ToLowerInvariant();
            if (value == "windowtext") return 0;
            var rgb = Regex.Match(value, @"rgba?\(\s*(\d{1,3})[\s,]+(\d{1,3})[\s,]+(\d{1,3})(?:[\s,/]+([\d.]+)%?)?\s*\)");
            if (rgb.Success)
            {
                if (rgb.Groups[4].Success && double.TryParse(rgb.Groups[4].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var alpha) && alpha < 0.05) return null;
                int C(int g) => Math.Min(255, int.Parse(rgb.Groups[g].Value, CultureInfo.InvariantCulture));
                return C(1) << 16 | C(2) << 8 | C(3);
            }
            var hex = Regex.Match(value, @"^#?([0-9a-f]{6})(?:[0-9a-f]{2})?$|^#([0-9a-f])([0-9a-f])([0-9a-f])$");
            if (hex.Success)
            {
                var h = hex.Groups[1].Success ? hex.Groups[1].Value
                    : string.Concat(Enumerable.Range(2, 3).Select(g => hex.Groups[g].Value + hex.Groups[g].Value));
                return int.Parse(h, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            }
            if (!Regex.IsMatch(value, "^[a-z]{3,24}$")) return null;
            var named = System.Drawing.Color.FromName(value);
            return named.IsKnownColor && !named.IsSystemColor && named.A > 0 ? named.ToArgb() & 0xFFFFFF : null;
        }

        /// <summary>Il colore dentro "background: #fff url(...) no-repeat".</summary>
        public static int? BackgroundColor(string value)
        {
            value = Regex.Replace(value, @"url\([^)]*\)", " ");
            foreach (Match m in Regex.Matches(value, @"rgba?\([^)]*\)|#[0-9a-f]{3,8}|[a-z-]+"))
                if (Color(m.Value) is { } c) return c;
            return null;
        }

        /// <summary>Misura in pixel ("12px", "9pt", "10"); null per percentuali e valori che non si capiscono.</summary>
        public static double? Pixels(string? value, double em = 14)
        {
            if (value == null) return null;
            var m = Regex.Match(value.Trim(), @"^(\d*\.?\d+)\s*(px|pt|em|rem|in|cm|mm)?$");
            if (!m.Success || !double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n)) return null;
            return Math.Min(5000, m.Groups[2].Value switch
            {
                "pt" => n * 4 / 3, "em" or "rem" => n * em, "in" => n * 96, "cm" => n * 96 / 2.54, "mm" => n * 96 / 25.4, _ => n,
            });
        }

        public static double? Percent(string? value)
        {
            var m = Regex.Match(value ?? "", @"^\s*(\d*\.?\d+)\s*%\s*$");
            return m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n) && n > 0 ? Math.Min(100, n) / 100 : null;
        }

        /// <summary>Dimensione del carattere in pixel, tra 7 e 48: né invisibile né enorme.</summary>
        public static double? FontSize(string value, double? parent)
        {
            double basis = parent ?? 14;
            double? px = value switch
            {
                "xx-small" => 9, "x-small" => 10, "small" => 13, "medium" => 16, "large" => 18, "x-large" => 24, "xx-large" => 32,
                "smaller" => basis / 1.2, "larger" => basis * 1.2,
                _ => Pixels(value, basis) ?? (Percent100(value) is { } p ? basis * p : null),
            };
            return px is > 0 ? Math.Clamp(px.Value, 7, 48) : null;
        }

        private static double? Percent100(string value) =>
            value.EndsWith('%') && double.TryParse(value[..^1], NumberStyles.Float, CultureInfo.InvariantCulture, out var n) ? n / 100 : null;

        /// <summary>I quattro valori di "padding" o "border-width": sinistra, sopra, destra, sotto.</summary>
        public static double[]? Box(string value)
        {
            var parts = value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(p => p switch
            {
                "thin" => 1, "medium" => 3, "thick" => 5, _ => Pixels(p) ?? 0,
            }).ToArray();
            return parts.Length switch
            {
                1 => new[] { parts[0], parts[0], parts[0], parts[0] },
                2 => new[] { parts[1], parts[0], parts[1], parts[0] },
                3 => new[] { parts[1], parts[0], parts[1], parts[2] },
                4 => new[] { parts[3], parts[0], parts[1], parts[2] },
                _ => null,
            };
        }

        private static readonly string[] Sides = { "left", "top", "right", "bottom" };

        /// <summary>Bordi di una cella o di una tabella; <paramref name="start"/> è quello degli attributi HTML.</summary>
        public static CellBorder[] Borders(IReadOnlyList<KeyValuePair<string, string>> css, CellBorder start)
        {
            var width = new double[4];
            var color = new int[4];
            var shown = new bool[4];
            for (int i = 0; i < 4; i++) { width[i] = start.Width; color[i] = start.Color; shown[i] = start.Width > 0; }

            void Shorthand(int i, string value)
            {
                shown[i] = false; width[i] = 1; color[i] = 0;
                foreach (Match m in Regex.Matches(value, @"rgba?\([^)]*\)|[^\s]+"))
                {
                    var v = m.Value;
                    if (v is "none" or "hidden") { shown[i] = false; return; }
                    if (v is "solid" or "dashed" or "dotted" or "double" or "groove" or "ridge" or "inset" or "outset") shown[i] = true;
                    else if (char.IsDigit(v[0]) || v[0] == '.' || v is "thin" or "medium" or "thick") width[i] = Box(v)![0];
                    else if (Color(v) is { } c) color[i] = c;
                }
            }

            foreach (var (name, value) in css)
            {
                if (!name.StartsWith("border", StringComparison.Ordinal)) continue;
                if (name == "border") { for (int i = 0; i < 4; i++) Shorthand(i, value); continue; }
                int side = Array.FindIndex(Sides, s => name == "border-" + s);
                if (side >= 0) { Shorthand(side, value); continue; }
                for (int i = 0; i < 4; i++)
                {
                    if (name == "border-width" && Box(value) is { } all) width[i] = all[i];
                    else if (name == $"border-{Sides[i]}-width") width[i] = Box(value)?[0] ?? width[i];
                    else if (name == "border-color" || name == $"border-{Sides[i]}-color") color[i] = Color(value.Split(' ')[0]) ?? color[i];
                    else if (name == "border-style" || name == $"border-{Sides[i]}-style")
                    {
                        shown[i] = !value.StartsWith("none", StringComparison.Ordinal) && !value.StartsWith("hidden", StringComparison.Ordinal);
                        if (shown[i] && width[i] <= 0) width[i] = 1;
                    }
                }
            }
            return Enumerable.Range(0, 4).Select(i => shown[i] && width[i] > 0 ? new CellBorder(Math.Clamp(width[i], 1, 12), color[i]) : default).ToArray();
        }
    }
}

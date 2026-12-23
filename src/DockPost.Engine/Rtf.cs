using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace DockPost.Engine
{
    /// <summary>
    /// Outlook tiene certi messaggi in RTF. Se l'RTF contiene l'HTML di partenza ([MS-OXRTFEX]) lo si estrae; altrimenti se
    /// ne ricava il testo. Legge soltanto: oggetti e immagini si saltano.
    /// </summary>
    internal static class Rtf
    {
        private struct State { public bool Skip, Hidden, Tag, Fonts; public int Font, Unicode; }

        public static string Convert(byte[] rtf, out bool isHtml)
        {
            var head = Encoding.ASCII.GetString(rtf, 0, Math.Min(rtf.Length, 512));
            bool html = isHtml = head.Contains(@"\fromhtml1", StringComparison.Ordinal);
            var output = new StringBuilder();
            var pending = new List<byte>();
            var fonts = new Dictionary<int, int>();
            int ansi = 1252, pendingPage = 1252, skipChars = 0;
            var stack = new Stack<State>();
            var state = new State { Unicode = 1, Font = -1 };
            int i = 0;

            bool Visible() => !state.Skip && !state.Hidden;
            void Flush()
            {
                if (pending.Count == 0) return;
                output.Append(PstReader.Decode(pending.ToArray(), pendingPage));
                pending.Clear();
            }
            void Char(byte b)
            {
                if (skipChars > 0) { skipChars--; return; }
                if (!Visible()) return;
                int page = fonts.TryGetValue(state.Font, out var p) ? p : ansi;
                if (page != pendingPage) { Flush(); pendingPage = page; }
                pending.Add(b);
            }
            void Str(string s)
            {
                if (skipChars > 0) { skipChars--; return; }
                if (!Visible()) return;
                Flush();
                output.Append(s);
            }

            while (i < rtf.Length)
            {
                byte c = rtf[i++];
                if (c == '{') { stack.Push(state); skipChars = 0; continue; }
                if (c == '}') { if (stack.Count > 0) state = stack.Pop(); skipChars = 0; continue; }
                if (c is (byte)'\r' or (byte)'\n' or 0) continue;
                if (c != '\\') { Char(c); continue; }
                if (i >= rtf.Length) break;

                c = rtf[i++];
                if (c == '\'')
                {
                    if (i + 1 < rtf.Length && byte.TryParse(Encoding.ASCII.GetString(rtf, i, 2), NumberStyles.HexNumber, null, out var hex)) Char(hex);
                    i += 2;
                    continue;
                }
                if (c == '*')
                {
                    // destinazione facoltativa: interessa solo quella con i pezzi di HTML
                    if (Follows(rtf, i, @"\htmltag") && html) { state.Tag = true; state.Skip = false; }
                    else state.Skip = true;
                    continue;
                }
                if (!IsLetter(c))
                {
                    switch (c)
                    {
                        case (byte)'~': Str(html ? "&nbsp;" : "\u00A0"); break;
                        case (byte)'_': Str(html ? "&shy;" : "\u00AD"); break;
                        case (byte)'\\' or (byte)'{' or (byte)'}': Char(c); break;
                        case (byte)'\r' or (byte)'\n': Str("\r\n"); break;
                    }
                    continue;
                }
                int start = i - 1;
                while (i < rtf.Length && IsLetter(rtf[i])) i++;
                var word = Encoding.ASCII.GetString(rtf, start, i - start);
                int number = i;
                if (i < rtf.Length && rtf[i] == '-') i++;
                while (i < rtf.Length && rtf[i] is >= (byte)'0' and <= (byte)'9') i++;
                bool has = int.TryParse(Encoding.ASCII.GetString(rtf, number, i - number), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int value);
                if (i < rtf.Length && rtf[i] == ' ') i++;

                switch (word)
                {
                    case "bin": i = (int)Math.Min(rtf.Length, (long)i + Math.Max(0, value)); break;
                    case "htmlrtf": if (html) state.Hidden = !has || value != 0; break;
                    case "ansicpg": if (value > 0) ansi = pendingPage = value; break;
                    case "uc": state.Unicode = Math.Max(0, value); break;
                    case "u":
                        Str(((char)(ushort)value).ToString());
                        skipChars = state.Unicode;
                        break;
                    case "fonttbl": state.Fonts = true; state.Skip = true; break;
                    case "colortbl" or "stylesheet" or "info" or "pict" or "object" or "header" or "footer" or "pntext" or "listtable" or "listoverridetable" or "generator":
                        state.Skip = true; break;
                    case "f": state.Font = value; break;
                    case "fcharset": if (state.Fonts && state.Font >= 0 && Codepage(value) is { } page) fonts[state.Font] = page; break;
                    case "plain": state.Font = -1; break;
                    case "par" or "line": Str("\r\n"); break;
                    case "tab": Str("\t"); break;
                    case "cell": if (!html) Str("\t"); break;
                    case "row": if (!html) Str("\r\n"); break;
                    case "lquote": Str(html ? "&lsquo;" : "\u2018"); break;
                    case "rquote": Str(html ? "&rsquo;" : "\u2019"); break;
                    case "ldblquote": Str(html ? "&ldquo;" : "\u201C"); break;
                    case "rdblquote": Str(html ? "&rdquo;" : "\u201D"); break;
                    case "bullet": Str(html ? "&bull;" : "\u2022"); break;
                    case "endash": Str(html ? "&ndash;" : "\u2013"); break;
                    case "emdash": Str(html ? "&mdash;" : "\u2014"); break;
                }
            }
            Flush();
            return output.ToString();
        }

        private static bool IsLetter(byte c) => c is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z';

        private static bool Follows(byte[] data, int at, string text)
        {
            while (at < data.Length && data[at] is (byte)' ' or (byte)'\r' or (byte)'\n') at++;
            if (at + text.Length > data.Length) return false;
            for (int k = 0; k < text.Length; k++) if (data[at + k] != text[k]) return false;
            return true;
        }

        private static int? Codepage(int charset) => charset switch
        {
            0 => 1252, 77 => 10000, 128 => 932, 129 => 949, 134 => 936, 136 => 950, 161 => 1253, 162 => 1254, 163 => 1258,
            177 => 1255, 178 => 1256, 186 => 1257, 204 => 1251, 222 => 874, 238 => 1250, _ => null,
        };
    }
}

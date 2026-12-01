using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using PdfSharp.Pdf.Advanced;
using PdfSharp.Pdf.IO;

namespace DockPDF.Engine
{
    /// <summary>
    /// La preparazione dei moduli: lettura di tutti i campi (anche pulsanti e firme) con le proprietà, e al
    /// salvataggio campi nuovi, spostati, cambiati o tolti. L'aspetto dei campi (/AP) si disegna qui, così si
    /// vedono uguali in tutti i lettori.
    /// </summary>
    public static partial class PdfFormDesign
    {
        private const int FfReadOnly = 1;
        private const int FfRequired = 1 << 1;
        private const int FfMultiline = 1 << 12;
        private const int FfNoToggleOff = 1 << 14;
        private const int FfRadio = 1 << 15;
        private const int FfPush = 1 << 16;
        private const int FfCombo = 1 << 17;
        private const int FfEdit = 1 << 18;
        private const int FfMultiSelect = 1 << 21;

        /// <summary>I bit di /Ff che decide la finestra delle proprietà (gli altri restano come sono).</summary>
        private const int FfOurs = FfReadOnly | FfRequired | FfMultiline | FfEdit | FfMultiSelect;

        // ---- Lettura ------------------------------------------------------------------------------------

        public static IReadOnlyList<DesignField> Read(string path, string? password, PdfFile view)
        {
            using var document = PdfForms.OpenForRead(path, password);
            return Read(document, view);
        }

        public static IReadOnlyList<DesignField> Read(byte[] bytes, PdfFile view)
        {
            using var document = PdfReader.Open(new MemoryStream(bytes), PdfDocumentOpenMode.Modify);
            return Read(document, view);
        }

        public static IReadOnlyList<DesignField> Read(PdfDocument document, PdfFile view)
        {
            var result = new List<DesignField>();
            int pages = Math.Min(view.PageCount, document.PageCount);
            for (int p = 0; p < pages; p++)
            {
                if (R(document.Pages[p].Elements["/Annots"]) is not PdfArray annots) continue;
                var g = view.Geometry(p);
                for (int i = 0; i < annots.Elements.Count; i++)
                {
                    if (R(annots.Elements[i]) is not PdfDictionary widget || Name(widget, "/Subtype") != "/Widget") continue;
                    var field = widget.Elements.ContainsKey("/T") ? widget : R(widget.Elements["/Parent"]) as PdfDictionary;
                    if (field == null) continue;
                    string name = PdfForms.FullName(field);
                    if (name.Length == 0) continue;
                    if (R(widget.Elements["/Rect"]) is not PdfArray rect || rect.Elements.Count < 4) continue;
                    var n = rect.Elements.Take(4).Select(PdfForms.Number).ToArray();
                    var box = g.ToView(Math.Min(n[0], n[2]), Math.Min(n[1], n[3]), Math.Max(n[0], n[2]), Math.Max(n[1], n[3]));
                    var kind = KindOf(field);
                    if (kind == null) continue;
                    var props = PropsOf(field, widget, kind.Value);
                    bool signed = kind == DesignFieldKind.Signature && PdfForms.Inherited(field, "/V") is PdfDictionary;
                    result.Add(new DesignField($"field-{p}-{i}", name, kind.Value, p, box, props) { Source = i, Signed = signed });
                }
            }
            return result;
        }

        private static DesignFieldKind? KindOf(PdfDictionary field)
        {
            string type = PdfForms.Inherited(field, "/FT") is PdfName ft ? ft.Value : "";
            int flags = Flags(field);
            return type switch
            {
                "/Tx" => IsDate(field) ? DesignFieldKind.Date : DesignFieldKind.Text,
                "/Btn" when (flags & FfPush) != 0 => DesignFieldKind.Button,
                "/Btn" when (flags & FfRadio) != 0 => DesignFieldKind.Radio,
                "/Btn" => DesignFieldKind.CheckBox,
                "/Ch" when (flags & FfCombo) != 0 => DesignFieldKind.ComboBox,
                "/Ch" => DesignFieldKind.ListBox,
                "/Sig" => DesignFieldKind.Signature,
                _ => null,
            };
        }

        private static int Flags(PdfDictionary field) => PdfForms.Inherited(field, "/Ff") is PdfInteger ff ? ff.Value : 0;

        /// <summary>Un campo data: il formato è un'azione JavaScript AFDate_Format (come fanno i lettori di PDF).</summary>
        private static bool IsDate(PdfDictionary field) => DateFormatOf(field) != null;

        private static string? DateFormatOf(PdfDictionary field)
        {
            if (R(field.Elements["/AA"]) is not PdfDictionary aa || R(aa.Elements["/F"]) is not PdfDictionary f) return null;
            string js = R(f.Elements["/JS"]) switch
            {
                PdfString s => s.Value,
                PdfDictionary { Stream: not null } stream => Encoding.Latin1.GetString(stream.Stream.UnfilteredValue),
                _ => "",
            };
            var m = Regex.Match(js, @"AFDate_Format(?:Ex)?\(\s*""([^""]*)""");
            return m.Success ? m.Groups[1].Value : null;
        }

        private static FieldProps PropsOf(PdfDictionary field, PdfDictionary widget, DesignFieldKind kind)
        {
            int flags = Flags(field);
            var props = new FieldProps
            {
                Tooltip = R(field.Elements["/TU"]) is PdfString tu ? tu.Value : "",
                ReadOnly = (flags & FfReadOnly) != 0,
                Required = (flags & FfRequired) != 0,
                Multiline = (flags & FfMultiline) != 0,
                Editable = (flags & FfEdit) != 0,
                MultiSelect = (flags & FfMultiSelect) != 0,
                MaxLength = PdfForms.Inherited(field, "/MaxLen") is PdfInteger ml ? ml.Value : 0,
                Align = (PdfForms.Inherited(field, "/Q") as PdfInteger)?.Value switch { 1 => FieldAlign.Center, 2 => FieldAlign.Right, _ => FieldAlign.Left },
                Default = PdfForms.Inherited(field, "/DV") switch
                {
                    PdfString s => s.Value,
                    PdfName nm => nm.Value.TrimStart('/'),
                    _ => "",
                },
                DateFormat = DateFormatOf(field) ?? "dd/mm/yyyy",
            };
            if (props.Default == "Off") props = props with { Default = "" };
            if (PdfForms.Inherited(field, "/Opt") is PdfArray opt)
                props = props with
                {
                    Options = opt.Elements.Select(o => R(o) switch
                    {
                        PdfString s => s.Value,
                        PdfArray pair when pair.Elements.Count > 1 && R(pair.Elements[1]) is PdfString d => d.Value,
                        _ => "",
                    }).ToList(),
                };
            string da = (R(widget.Elements["/DA"]) as PdfString ?? PdfForms.Inherited(field, "/DA") as PdfString)?.Value ?? "";
            var size = Regex.Match(da, @"/\S+\s+([\d.]+)\s+Tf");
            if (size.Success && double.TryParse(size.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var fs)) props = props with { FontSize = fs };
            if (ColorOfDa(da) is { } textColor) props = props with { TextColor = textColor };
            if (R(widget.Elements["/MK"]) is PdfDictionary mk)
            {
                props = props with
                {
                    Border = ColorOf(R(mk.Elements["/BC"]) as PdfArray) ?? Argb.Transparent,
                    Fill = ColorOf(R(mk.Elements["/BG"]) as PdfArray) ?? Argb.Transparent,
                };
                if (R(mk.Elements["/CA"]) is PdfString ca)
                {
                    if (kind == DesignFieldKind.Button) props = props with { Caption = ca.Value };
                    else if (kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio) props = props with { Check = StyleOf(ca.Value) };
                }
            }
            else
            {
                props = props with { Border = Argb.Transparent };
            }
            if (kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio && PdfForms.OnState(widget) is { } on) props = props with { Export = on };
            return props;
        }

        private static Argb? ColorOfDa(string da)
        {
            var rgb = Regex.Match(da, @"([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+rg");
            if (rgb.Success)
                return Argb.FromRgb(Byte(rgb.Groups[1].Value), Byte(rgb.Groups[2].Value), Byte(rgb.Groups[3].Value));
            var gray = Regex.Match(da, @"([\d.]+)\s+g\b");
            if (gray.Success)
            {
                byte v = Byte(gray.Groups[1].Value);
                return Argb.FromRgb(v, v, v);
            }
            return null;
        }

        private static byte Byte(string s) =>
            (byte)Math.Clamp(Math.Round(double.Parse(s, CultureInfo.InvariantCulture) * 255), 0, 255);

        private static Argb? ColorOf(PdfArray? a)
        {
            if (a == null) return null;
            var v = a.Elements.Select(PdfForms.Number).Select(x => (byte)Math.Clamp(Math.Round(x * 255), 0, 255)).ToArray();
            return v.Length switch
            {
                1 => Argb.FromRgb(v[0], v[0], v[0]),
                3 => Argb.FromRgb(v[0], v[1], v[2]),
                4 => Argb.FromRgb((byte)((255 - v[0]) * (255 - v[3]) / 255), (byte)((255 - v[1]) * (255 - v[3]) / 255), (byte)((255 - v[2]) * (255 - v[3]) / 255)),
                _ => null,
            };
        }

        /// <summary>I caratteri ZapfDingbats che i lettori usano per i segni delle caselle.</summary>
        private static CheckStyle StyleOf(string ca) => ca switch
        {
            "l" => CheckStyle.Circle,
            "8" => CheckStyle.Cross,
            "u" => CheckStyle.Diamond,
            "n" => CheckStyle.Square,
            "H" => CheckStyle.Star,
            _ => CheckStyle.Check,
        };

        private static string Dingbat(CheckStyle style) => style switch
        {
            CheckStyle.Circle => "l",
            CheckStyle.Cross => "8",
            CheckStyle.Diamond => "u",
            CheckStyle.Square => "n",
            CheckStyle.Star => "H",
            _ => "4",
        };

        /// <summary>Un nome libero per un campo nuovo del tipo indicato: Testo1, Testo2...</summary>
        public static string FreeName(string prefix, IEnumerable<string> taken)
        {
            var set = taken.ToHashSet(StringComparer.Ordinal);
            for (int i = 1; ; i++)
                if (!set.Contains(prefix + i)) return prefix + i;
        }

        // ---- Scrittura ----------------------------------------------------------------------------------

        /// <summary>
        /// Prepara le modifiche ai campi: i dizionari si trovano subito (gli indici delle annotazioni valgono finché
        /// non si toglie niente), poi l'azione restituita applica i cambiamenti.
        /// </summary>
        public static Action Prepare(PdfDocument document, IReadOnlyList<PageGeometry> geometry,
            IReadOnlyList<DesignField> original, IReadOnlyList<DesignField> current, IReadOnlyDictionary<string, string>? values = null)
        {
            var dicts = new Dictionary<string, PdfDictionary>();
            foreach (var o in original)
            {
                if (o.Source < 0 || o.Page >= document.PageCount) continue;
                if (R(document.Pages[o.Page].Elements["/Annots"]) is PdfArray a && o.Source < a.Elements.Count
                    && R(a.Elements[o.Source]) is PdfDictionary d && Name(d, "/Subtype") == "/Widget")
                    dicts[o.Id] = d;
            }
            return () =>
            {
                var currentById = current.ToDictionary(f => f.Id);
                var originalById = original.ToDictionary(f => f.Id);
                var groups = new Dictionary<string, PdfDictionary>(StringComparer.Ordinal);
                foreach (var o in original)
                {
                    if (!dicts.TryGetValue(o.Id, out var widget)) continue;
                    if (!currentById.TryGetValue(o.Id, out var c))
                    {
                        RemoveWidget(document, widget);
                        continue;
                    }
                    if (c == o || o.Signed) continue;
                    var field = widget.Elements.ContainsKey("/T") ? widget : R(widget.Elements["/Parent"]) as PdfDictionary ?? widget;
                    if (c.Name != o.Name || c.Kind != o.Kind || c.Page != o.Page)
                    {
                        // un altro campo: si toglie e se ne fa uno nuovo
                        RemoveWidget(document, widget);
                        Create(document, geometry[c.Page], c, groups);
                        continue;
                    }
                    if (c.Box != o.Box) widget.Elements["/Rect"] = Rect(document, geometry[c.Page], c.Box);
                    if (!c.Props.SameAs(o.Props)) ApplyProps(document, field, widget, c);
                    string value = values != null && values.TryGetValue(c.Name, out var v) ? v : ValueOf(field);
                    SetAppearance(document, geometry[c.Page], field, widget, c, value);
                }
                foreach (var c in current)
                {
                    if (originalById.TryGetValue(c.Id, out var before) && (dicts.ContainsKey(c.Id) || before == c)) continue;
                    if (c.Page < 0 || c.Page >= document.PageCount) continue;
                    Create(document, geometry[c.Page], c, groups);
                }
                // i campi nuovi si vedono subito in tutti i lettori (anche quelli che non leggono l'aspetto)
                if (current.Count > 0 && Acro(document, create: false) is { } acro) acro.Elements.SetBoolean("/NeedAppearances", true);
            };
        }

        private static string ValueOf(PdfDictionary field) => PdfForms.Inherited(field, "/V") switch
        {
            PdfString s => s.Value,
            PdfName n => n.Value.TrimStart('/'),
            PdfArray a when a.Elements.Count > 0 && R(a.Elements[0]) is PdfString s0 => s0.Value,
            _ => "",
        };

        /// <summary>Il dizionario /AcroForm del documento, creato se serve con i caratteri per i campi.</summary>
        private static PdfDictionary? Acro(PdfDocument document, bool create)
        {
            var catalog = document.Internals.Catalog;
            if (R(catalog.Elements["/AcroForm"]) is PdfDictionary acro) return acro;
            if (!create) return null;
            acro = new PdfDictionary(document);
            document.Internals.AddObject(acro);
            acro.Elements["/Fields"] = new PdfArray(document);
            acro.Elements["/DA"] = new PdfString("/Helv 0 Tf 0 g");
            catalog.Elements["/AcroForm"] = acro.Reference!;
            return acro;
        }

        private static PdfArray Fields(PdfDocument document)
        {
            var acro = Acro(document, create: true)!;
            if (R(acro.Elements["/Fields"]) is not PdfArray fields)
            {
                fields = new PdfArray(document);
                acro.Elements["/Fields"] = fields;
            }
            // i caratteri che i lettori usano per ridisegnare i campi
            if (R(acro.Elements["/DR"]) is not PdfDictionary dr)
            {
                dr = new PdfDictionary(document);
                acro.Elements["/DR"] = dr;
            }
            if (R(dr.Elements["/Font"]) is not PdfDictionary fonts)
            {
                fonts = new PdfDictionary(document);
                dr.Elements["/Font"] = fonts;
            }
            if (!fonts.Elements.ContainsKey("/Helv")) fonts.Elements["/Helv"] = StandardFont(document, "/Helvetica", true);
            if (!fonts.Elements.ContainsKey("/ZaDb")) fonts.Elements["/ZaDb"] = StandardFont(document, "/ZapfDingbats", false);
            if (!acro.Elements.ContainsKey("/DA")) acro.Elements["/DA"] = new PdfString("/Helv 0 Tf 0 g");
            return fields;
        }

        private static PdfReference StandardFont(PdfDocument document, string baseFont, bool winAnsi)
        {
            var font = new PdfDictionary(document);
            font.Elements["/Type"] = new PdfName("/Font");
            font.Elements["/Subtype"] = new PdfName("/Type1");
            font.Elements["/BaseFont"] = new PdfName(baseFont);
            if (winAnsi) font.Elements["/Encoding"] = new PdfName("/WinAnsiEncoding");
            document.Internals.AddObject(font);
            return font.Reference!;
        }

        /// <summary>Tutti i nomi completi dei campi già nel documento.</summary>
        private static HashSet<string> Names(PdfDocument document)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            if (Acro(document, create: false) is not { } acro || R(acro.Elements["/Fields"]) is not PdfArray fields) return names;
            void Walk(PdfArray list, int depth)
            {
                if (depth > 16) return;
                foreach (var item in list.Elements)
                {
                    if (R(item) is not PdfDictionary d) continue;
                    var name = PdfForms.FullName(d);
                    if (name.Length > 0) names.Add(name);
                    if (R(d.Elements["/Kids"]) is PdfArray kids) Walk(kids, depth + 1);
                }
            }
            Walk(fields, 0);
            return names;
        }

        private static void Create(PdfDocument document, PageGeometry g, DesignField c, Dictionary<string, PdfDictionary> groups)
        {
            var fields = Fields(document);
            var page = document.Pages[c.Page];
            string name = c.Name.Replace('.', '_').Trim();
            if (name.Length == 0) name = "Campo";

            var widget = new PdfDictionary(document);
            document.Internals.AddObject(widget);
            widget.Elements["/Type"] = new PdfName("/Annot");
            widget.Elements["/Subtype"] = new PdfName("/Widget");
            widget.Elements["/P"] = page.Reference;
            widget.Elements["/F"] = new PdfInteger(4);
            widget.Elements["/Rect"] = Rect(document, g, c.Box);

            PdfDictionary field;
            if (c.Kind == DesignFieldKind.Radio)
            {
                // il gruppo: uno già nel documento con lo stesso nome, oppure nuovo
                if (!groups.TryGetValue(name, out var parent))
                {
                    parent = fields.Elements.Select(R).OfType<PdfDictionary>()
                        .FirstOrDefault(d => R(d.Elements["/T"]) is PdfString t && t.Value == name && KindOf(d) == DesignFieldKind.Radio)!;
                    if (parent == null)
                    {
                        parent = new PdfDictionary(document);
                        document.Internals.AddObject(parent);
                        parent.Elements["/FT"] = new PdfName("/Btn");
                        parent.Elements["/T"] = Str(name);
                        parent.Elements["/Ff"] = new PdfInteger(FfRadio | FfNoToggleOff);
                        parent.Elements["/V"] = new PdfName("/Off");
                        parent.Elements["/Kids"] = new PdfArray(document);
                        fields.Elements.Add(parent.Reference!);
                    }
                    groups[name] = parent;
                }
                if (R(parent.Elements["/Kids"]) is not PdfArray kids)
                {
                    kids = new PdfArray(document);
                    parent.Elements["/Kids"] = kids;
                }
                kids.Elements.Add(widget.Reference!);
                widget.Elements["/Parent"] = parent.Reference!;
                field = parent;
            }
            else
            {
                var taken = Names(document);
                if (taken.Contains(name)) name = FreeName(name + "_", taken);
                widget.Elements["/T"] = Str(name);
                widget.Elements["/FT"] = new PdfName(c.Kind switch
                {
                    DesignFieldKind.Text or DesignFieldKind.Date => "/Tx",
                    DesignFieldKind.ComboBox or DesignFieldKind.ListBox => "/Ch",
                    DesignFieldKind.Signature => "/Sig",
                    _ => "/Btn",
                });
                fields.Elements.Add(widget.Reference!);
                field = widget;
            }
            ApplyProps(document, field, widget, c);
            string value = c.Props.Default;
            if (c.Kind is DesignFieldKind.Text or DesignFieldKind.Date or DesignFieldKind.ComboBox or DesignFieldKind.ListBox && value.Length > 0)
                field.Elements["/V"] = Str(value);
            if (c.Kind == DesignFieldKind.CheckBox)
                field.Elements["/V"] = new PdfName(value.Length > 0 && value != "Off" ? "/" + PdfName(c.Props.Export) : "/Off");
            if (c.Kind == DesignFieldKind.Radio && value.Length > 0 && value == c.Props.Export)
                field.Elements["/V"] = new PdfName("/" + PdfName(c.Props.Export));
            SetAppearance(document, g, field, widget, c, ValueOf(field));

            if (R(page.Elements["/Annots"]) is not PdfArray annots)
            {
                annots = new PdfArray(document);
                page.Elements["/Annots"] = annots;
            }
            annots.Elements.Add(widget.Reference!);
        }

        /// <summary>Le proprietà nel dizionario del campo (flag, testo d'aiuto, voci...) e del suo riquadro (colori).</summary>
        private static void ApplyProps(PdfDocument document, PdfDictionary field, PdfDictionary widget, DesignField c)
        {
            var p = c.Props;
            int flags = Flags(field) & ~FfOurs;
            if (p.ReadOnly) flags |= FfReadOnly;
            if (p.Required) flags |= FfRequired;
            switch (c.Kind)
            {
                case DesignFieldKind.Text:
                case DesignFieldKind.Date:
                    if (p.Multiline && c.Kind == DesignFieldKind.Text) flags |= FfMultiline;
                    break;
                case DesignFieldKind.ComboBox:
                    flags |= FfCombo;
                    if (p.Editable) flags |= FfEdit;
                    break;
                case DesignFieldKind.ListBox:
                    flags &= ~FfCombo;
                    if (p.MultiSelect) flags |= FfMultiSelect;
                    break;
                case DesignFieldKind.Button:
                    flags |= FfPush;
                    break;
                case DesignFieldKind.Radio:
                    flags |= FfRadio | FfNoToggleOff;
                    break;
            }
            if (c.Kind != DesignFieldKind.Signature) field.Elements["/Ff"] = new PdfInteger(flags);
            if (p.Tooltip.Length > 0) field.Elements["/TU"] = Str(p.Tooltip);
            else field.Elements.Remove("/TU");

            if (c.Kind is DesignFieldKind.Text && p.MaxLength > 0) field.Elements["/MaxLen"] = new PdfInteger(p.MaxLength);
            else field.Elements.Remove("/MaxLen");

            if (c.Kind is DesignFieldKind.ComboBox or DesignFieldKind.ListBox)
            {
                var opt = new PdfArray(document);
                foreach (var o in p.Options) opt.Elements.Add(Str(o));
                field.Elements["/Opt"] = opt;
            }

            if (c.Kind is DesignFieldKind.Text or DesignFieldKind.Date or DesignFieldKind.ComboBox or DesignFieldKind.ListBox)
            {
                if (p.Default.Length > 0) field.Elements["/DV"] = Str(p.Default);
                else field.Elements.Remove("/DV");
                field.Elements["/Q"] = new PdfInteger(p.Align switch { FieldAlign.Center => 1, FieldAlign.Right => 2, _ => 0 });
            }
            else if (c.Kind == DesignFieldKind.CheckBox)
            {
                field.Elements["/DV"] = new PdfName(p.Default.Length > 0 && p.Default != "Off" ? "/" + PdfName(p.Export) : "/Off");
            }
            else if (c.Kind == DesignFieldKind.Radio && p.Default == p.Export && p.Default.Length > 0)
            {
                field.Elements["/DV"] = new PdfName("/" + PdfName(p.Export));
            }

            var t = p.TextColor;
            string da = FormattableString.Invariant($"/{(c.Kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio ? "ZaDb" : "Helv")} {p.FontSize:0.##} Tf {t.R / 255.0:0.###} {t.G / 255.0:0.###} {t.B / 255.0:0.###} rg");
            if (c.Kind != DesignFieldKind.Signature)
            {
                widget.Elements["/DA"] = new PdfString(da);
                if (!ReferenceEquals(field, widget)) widget.Elements.Remove("/DA");
                field.Elements["/DA"] = new PdfString(da);
            }

            if (c.Kind == DesignFieldKind.Date)
            {
                var aa = new PdfDictionary(document);
                aa.Elements["/F"] = Js(document, $"AFDate_FormatEx(\"{p.DateFormat}\");");
                aa.Elements["/K"] = Js(document, $"AFDate_KeystrokeEx(\"{p.DateFormat}\");");
                field.Elements["/AA"] = aa;
            }
            else if (c.Kind == DesignFieldKind.Text && R(field.Elements["/AA"]) is PdfDictionary oldAa && DateFormatOf(field) != null)
            {
                oldAa.Elements.Remove("/F");
                oldAa.Elements.Remove("/K");
            }

            var mk = R(widget.Elements["/MK"]) as PdfDictionary ?? new PdfDictionary(document);
            SetColor(document, mk, "/BC", p.Border);
            SetColor(document, mk, "/BG", p.Fill);
            if (c.Kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio) mk.Elements["/CA"] = new PdfString(Dingbat(p.Check));
            else if (c.Kind == DesignFieldKind.Button) mk.Elements["/CA"] = Str(p.Caption);
            widget.Elements["/MK"] = mk;
            var bs = new PdfDictionary(document);
            bs.Elements["/W"] = new PdfInteger(p.Border.A == 0 ? 0 : 1);
            bs.Elements["/S"] = new PdfName("/S");
            widget.Elements["/BS"] = bs;
            if (c.Kind == DesignFieldKind.Button)
                widget.Elements["/H"] = new PdfName("/P");
        }

        private static PdfDictionary Js(PdfDocument document, string script)
        {
            var action = new PdfDictionary(document);
            action.Elements["/S"] = new PdfName("/JavaScript");
            action.Elements["/JS"] = new PdfString(script);
            return action;
        }

        private static void SetColor(PdfDocument document, PdfDictionary mk, string key, Argb color)
        {
            if (color.A == 0) mk.Elements.Remove(key);
            else mk.Elements[key] = new PdfArray(document, new PdfReal(Math.Round(color.R / 255.0, 3)), new PdfReal(Math.Round(color.G / 255.0, 3)), new PdfReal(Math.Round(color.B / 255.0, 3)));
        }

        /// <summary>Toglie un riquadro dalla pagina e dal modulo (con il campo, se era l'ultimo riquadro).</summary>
        private static void RemoveWidget(PdfDocument document, PdfDictionary widget)
        {
            for (int p = 0; p < document.PageCount; p++)
                if (R(document.Pages[p].Elements["/Annots"]) is PdfArray annots)
                    for (int i = annots.Elements.Count - 1; i >= 0; i--)
                        if (ReferenceEquals(R(annots.Elements[i]), widget)) annots.Elements.RemoveAt(i);
            RemoveFromTree(document, widget);
        }

        private static void RemoveFromTree(PdfDocument document, PdfDictionary node)
        {
            if (R(node.Elements["/Parent"]) is PdfDictionary parent && R(parent.Elements["/Kids"]) is PdfArray kids)
            {
                for (int i = kids.Elements.Count - 1; i >= 0; i--)
                    if (ReferenceEquals(R(kids.Elements[i]), node)) kids.Elements.RemoveAt(i);
                if (kids.Elements.Count == 0) RemoveFromTree(document, parent);
                return;
            }
            if (Acro(document, create: false) is { } acro && R(acro.Elements["/Fields"]) is PdfArray fields)
                for (int i = fields.Elements.Count - 1; i >= 0; i--)
                    if (ReferenceEquals(R(fields.Elements[i]), node)) fields.Elements.RemoveAt(i);
        }

        private static PdfArray Rect(PdfDocument document, PageGeometry g, PageRect box)
        {
            var a = g.FromView(box.X, box.Y);
            var b = g.FromView(box.Right, box.Bottom);
            return new PdfArray(document, new PdfReal(Math.Round(Math.Min(a.X, b.X), 3)), new PdfReal(Math.Round(Math.Min(a.Y, b.Y), 3)),
                new PdfReal(Math.Round(Math.Max(a.X, b.X), 3)), new PdfReal(Math.Round(Math.Max(a.Y, b.Y), 3)));
        }

        /// <summary>
        /// Toglie dal modulo il campo firma vuoto con questo nome e dice dov'era (pagina e riquadro nelle coordinate
        /// del PDF): la firma digitale lo sostituisce.
        /// </summary>
        internal static (int Page, XRect Rect)? TakeSignatureField(PdfDocument document, string name)
        {
            for (int p = 0; p < document.PageCount; p++)
            {
                if (R(document.Pages[p].Elements["/Annots"]) is not PdfArray annots) continue;
                foreach (var item in annots.Elements.ToList())
                {
                    if (R(item) is not PdfDictionary widget || Name(widget, "/Subtype") != "/Widget") continue;
                    var field = widget.Elements.ContainsKey("/T") ? widget : R(widget.Elements["/Parent"]) as PdfDictionary;
                    if (field == null || PdfForms.FullName(field) != name || KindOf(field) != DesignFieldKind.Signature) continue;
                    if (PdfForms.Inherited(field, "/V") is PdfDictionary) return null; // già firmato
                    if (R(widget.Elements["/Rect"]) is not PdfArray rect || rect.Elements.Count < 4) return null;
                    var n = rect.Elements.Take(4).Select(PdfForms.Number).ToArray();
                    RemoveWidget(document, widget);
                    return (p, new XRect(Math.Min(n[0], n[2]), Math.Min(n[1], n[3]), Math.Abs(n[2] - n[0]), Math.Abs(n[3] - n[1])));
                }
            }
            return null;
        }

        /// <summary>
        /// Toglie dal modulo i campi che non hanno più riquadri sulle pagine (per esempio dopo un oscuramento):
        /// così i loro valori non restano nascosti nel file.
        /// </summary>
        internal static void RemoveOrphanFields(PdfDocument document)
        {
            if (Acro(document, create: false) is not { } acro || R(acro.Elements["/Fields"]) is not PdfArray fields) return;
            var onPages = new HashSet<PdfDictionary>(ReferenceEqualityComparer.Instance);
            for (int p = 0; p < document.PageCount; p++)
                if (R(document.Pages[p].Elements["/Annots"]) is PdfArray annots)
                    foreach (var item in annots.Elements)
                        if (R(item) is PdfDictionary d) onPages.Add(d);
            // true se il nodo (o qualcuno sotto) ha ancora un riquadro su una pagina
            bool Keep(PdfDictionary node, int depth)
            {
                if (depth > 32) return true;
                if (R(node.Elements["/Kids"]) is PdfArray kids && kids.Elements.Count > 0)
                {
                    for (int i = kids.Elements.Count - 1; i >= 0; i--)
                        if (R(kids.Elements[i]) is not PdfDictionary kid || !Keep(kid, depth + 1)) kids.Elements.RemoveAt(i);
                    return kids.Elements.Count > 0;
                }
                return onPages.Contains(node);
            }
            for (int i = fields.Elements.Count - 1; i >= 0; i--)
                if (R(fields.Elements[i]) is not PdfDictionary f || !Keep(f, 0)) fields.Elements.RemoveAt(i);
        }

        // ---- Aspetto ------------------------------------------------------------------------------------

        /// <summary>Disegna l'aspetto del riquadro (/AP) per il valore indicato.</summary>
        private static void SetAppearance(PdfDocument document, PageGeometry g, PdfDictionary field, PdfDictionary widget, DesignField c, string value)
        {
            var ap = new PdfDictionary(document);
            if (c.Kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio)
            {
                string on = PdfName(c.Props.Export);
                var normal = new PdfDictionary(document);
                normal.Elements["/" + on] = Form(document, g, c.Box, p => FieldPainter.Toggle(p, c, true));
                normal.Elements["/Off"] = Form(document, g, c.Box, p => FieldPainter.Toggle(p, c, false));
                ap.Elements["/N"] = normal;
                bool checkedNow = c.Kind == DesignFieldKind.CheckBox ? value.Length > 0 && value != "Off" && value != "false" : value == c.Props.Export || value == on;
                widget.Elements["/AS"] = new PdfName(checkedNow ? "/" + on : "/Off");
            }
            else
            {
                ap.Elements["/N"] = Form(document, g, c.Box, p => FieldPainter.Paint(p, c, value));
            }
            widget.Elements["/AP"] = ap;
        }

        private static PdfReference Form(PdfDocument document, PageGeometry g, PageRect box, Action<FieldPainter> paint)
        {
            var a = g.FromView(box.X, box.Y);
            var b = g.FromView(box.Right, box.Bottom);
            var painter = new FieldPainter(g);
            paint(painter);
            var form = new PdfDictionary(document);
            form.Elements["/Type"] = new PdfName("/XObject");
            form.Elements["/Subtype"] = new PdfName("/Form");
            form.Elements["/BBox"] = new PdfArray(document, new PdfReal(Math.Min(a.X, b.X)), new PdfReal(Math.Min(a.Y, b.Y)), new PdfReal(Math.Max(a.X, b.X)), new PdfReal(Math.Max(a.Y, b.Y)));
            var resources = new PdfDictionary(document);
            var fonts = new PdfDictionary(document);
            fonts.Elements["/Helv"] = StandardFont(document, "/Helvetica", true);
            resources.Elements["/Font"] = fonts;
            form.Elements["/Resources"] = resources;
            form.CreateStream(Encoding.Latin1.GetBytes(painter.ToString()));
            document.Internals.AddObject(form);
            return form.Reference!;
        }

        // ---- Utilità ------------------------------------------------------------------------------------

        internal static PdfItem? R(PdfItem? item) => item is PdfReference r ? r.Value : item;

        private static string? Name(PdfDictionary d, string key) => R(d.Elements[key]) is PdfName n ? n.Value : null;

        private static PdfString Str(string s) => new(s, s.All(ch => ch < 128) ? PdfStringEncoding.PDFDocEncoding : PdfStringEncoding.Unicode);

        /// <summary>
        /// Un nome PDF semplice per lo stato di una casella: lettere senza accenti, cifre e pochi segni ("Sì" → "Si"),
        /// così lo leggono bene tutti i lettori.
        /// </summary>
        internal static string PdfName(string value)
        {
            var sb = new StringBuilder();
            foreach (char ch in value.Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
                sb.Append(ch is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z') or (>= '0' and <= '9') or '_' or '-' or '.' ? ch : '_');
            }
            return sb.Length == 0 ? "Si" : sb.ToString();
        }
    }

    /// <summary>
    /// Operatori PDF per l'aspetto dei campi, scritti "come si vede la pagina" (origine in alto a sinistra): la
    /// matrice iniziale porta nello spazio della pagina, anche girata.
    /// </summary>
    internal sealed class FieldPainter
    {
        private readonly StringBuilder _s = new();
        private static XGraphics? _measure;
        private static readonly object MeasureLock = new();

        public FieldPainter(PageGeometry g)
        {
            var o = g.FromView(0, 0);
            var x = g.FromView(1, 0);
            var y = g.FromView(0, 1);
            Op($"q {N(x.X - o.X)} {N(x.Y - o.Y)} {N(y.X - o.X)} {N(y.Y - o.Y)} {N(o.X)} {N(o.Y)} cm");
        }

        public void Op(string s) => _s.Append(s).Append('\n');

        public override string ToString() => _s + "Q\n";

        public static string N(double v) => Math.Round(v, 3).ToString("0.###", CultureInfo.InvariantCulture);

        private void FillColor(Argb c) => Op($"{N(c.R / 255.0)} {N(c.G / 255.0)} {N(c.B / 255.0)} rg");

        private void StrokeColor(Argb c) => Op($"{N(c.R / 255.0)} {N(c.G / 255.0)} {N(c.B / 255.0)} RG");

        private void Frame(PageRect b, FieldProps p, bool round = false)
        {
            if (p.Fill.A > 0)
            {
                FillColor(p.Fill);
                if (round) Ellipse(b, "f");
                else Op($"{N(b.X)} {N(b.Y)} {N(b.Width)} {N(b.Height)} re f");
            }
            if (p.Border.A > 0)
            {
                StrokeColor(p.Border);
                Op("1 w");
                var inner = new PageRect(b.X + 0.5, b.Y + 0.5, Math.Max(0, b.Width - 1), Math.Max(0, b.Height - 1));
                if (round) Ellipse(inner, "S");
                else Op($"{N(inner.X)} {N(inner.Y)} {N(inner.Width)} {N(inner.Height)} re S");
            }
        }

        private void Ellipse(PageRect b, string paint)
        {
            double cx = b.X + b.Width / 2, cy = b.Y + b.Height / 2, rx = b.Width / 2, ry = b.Height / 2, k = 0.5523;
            Op($"{N(cx + rx)} {N(cy)} m");
            Op($"{N(cx + rx)} {N(cy + ry * k)} {N(cx + rx * k)} {N(cy + ry)} {N(cx)} {N(cy + ry)} c");
            Op($"{N(cx - rx * k)} {N(cy + ry)} {N(cx - rx)} {N(cy + ry * k)} {N(cx - rx)} {N(cy)} c");
            Op($"{N(cx - rx)} {N(cy - ry * k)} {N(cx - rx * k)} {N(cy - ry)} {N(cx)} {N(cy - ry)} c");
            Op($"{N(cx + rx * k)} {N(cy - ry)} {N(cx + rx)} {N(cy - ry * k)} {N(cx + rx)} {N(cy)} c");
            Op(paint);
        }

        /// <summary>Larghezza del testo in Helvetica (si misura con un carattere uguale nelle misure).</summary>
        public static double Width(string text, double size)
        {
            if (text.Length == 0) return 0;
            lock (MeasureLock)
            {
                PdfFonts.Install();
                _measure ??= XGraphics.CreateMeasureContext(new XSize(2000, 2000), XGraphicsUnit.Point, XPageDirection.Downwards);
                var font = PdfEditor.Font(FontFamilyKind.Sans, 100);
                return _measure.MeasureString(text, font).Width * size / 100;
            }
        }

        private void Text(double x, double baseline, double size, Argb color, string text)
        {
            FillColor(color);
            Op($"BT /Helv {N(size)} Tf 1 0 0 -1 {N(x)} {N(baseline)} Tm {Literal(text)} Tj ET");
        }

        /// <summary>Testo, elenchi, pulsanti e firme.</summary>
        public static void Paint(FieldPainter p, DesignField c, string value)
        {
            var b = c.Box;
            var props = c.Props;
            switch (c.Kind)
            {
                case DesignFieldKind.Button:
                {
                    var look = props.Fill.A == 0 ? props with { Fill = Argb.FromRgb(0xE5, 0xE7, 0xEB) } : props;
                    p.Frame(b, look);
                    double size = props.FontSize > 0 ? props.FontSize : Math.Clamp(b.Height * 0.5, 4, 12);
                    double w = Width(props.Caption, size);
                    p.Text(b.X + (b.Width - w) / 2, b.Y + b.Height / 2 + size * 0.35, size, props.TextColor, props.Caption);
                    return;
                }
                case DesignFieldKind.Signature:
                    p.Frame(b, props);
                    return;
                case DesignFieldKind.ListBox:
                {
                    p.Frame(b, props);
                    double size = props.FontSize > 0 ? props.FontSize : 10;
                    double line = size * 1.25;
                    p.Op($"q {N(b.X + 1)} {N(b.Y + 1)} {N(Math.Max(0, b.Width - 2))} {N(Math.Max(0, b.Height - 2))} re W n");
                    double y = b.Y + 1;
                    foreach (var option in props.Options)
                    {
                        if (y > b.Bottom) break;
                        if (option == value)
                        {
                            p.FillColor(Argb.FromRgb(0x99, 0xC1, 0xF0));
                            p.Op($"{N(b.X + 1)} {N(y)} {N(b.Width - 2)} {N(line)} re f");
                        }
                        p.Text(b.X + 3, y + size * 0.95, size, props.TextColor, option);
                        y += line;
                    }
                    p.Op("Q");
                    return;
                }
                default:
                {
                    // testo, data, elenco a discesa
                    p.Frame(b, props);
                    p.Op("/Tx BMC");
                    p.Op($"q {N(b.X + 1)} {N(b.Y + 1)} {N(Math.Max(0, b.Width - 2))} {N(Math.Max(0, b.Height - 2))} re W n");
                    bool multiline = props.Multiline && c.Kind == DesignFieldKind.Text;
                    double size = props.FontSize > 0 ? props.FontSize : multiline ? 10 : Math.Clamp((b.Height - 4) * 0.72, 4, 12);
                    if (value.Length > 0)
                    {
                        if (multiline)
                        {
                            double y = b.Y + 2 + size;
                            foreach (var line in Wrap(value, size, b.Width - 4))
                            {
                                p.Text(Align(b, props.Align, Width(line, size), 2), y, size, props.TextColor, line);
                                y += size * 1.15;
                            }
                        }
                        else
                        {
                            string shown = value.Replace("\r", " ").Replace("\n", " ");
                            double right = c.Kind == DesignFieldKind.ComboBox ? b.Height : 0;
                            var area = b with { Width = b.Width - right };
                            p.Text(Align(area, props.Align, Width(shown, size), 2), b.Y + b.Height / 2 + size * 0.35, size, props.TextColor, shown);
                        }
                    }
                    p.Op("Q");
                    p.Op("EMC");
                    if (c.Kind == DesignFieldKind.ComboBox)
                    {
                        // la freccia dell'elenco a discesa
                        double s = Math.Min(b.Height, 14) * 0.3, cx = b.Right - b.Height / 2, cy = b.Y + b.Height / 2;
                        p.FillColor(Argb.FromRgb(0x4B, 0x55, 0x63));
                        p.Op($"{N(cx - s)} {N(cy - s / 2)} m {N(cx + s)} {N(cy - s / 2)} l {N(cx)} {N(cy + s / 2)} l f");
                    }
                    return;
                }
            }
        }

        private static double Align(PageRect b, FieldAlign align, double width, double pad) => align switch
        {
            FieldAlign.Center => b.X + (b.Width - width) / 2,
            FieldAlign.Right => b.Right - pad - width,
            _ => b.X + pad,
        };

        private static IEnumerable<string> Wrap(string text, double size, double width)
        {
            foreach (var paragraph in text.Replace("\r", "").Split('\n'))
            {
                var line = "";
                foreach (var word in paragraph.Split(' '))
                {
                    var candidate = line.Length == 0 ? word : line + " " + word;
                    if (line.Length > 0 && Width(candidate, size) > width)
                    {
                        yield return line;
                        line = word;
                    }
                    else line = candidate;
                }
                yield return line;
            }
        }

        /// <summary>Casella o pulsante d'opzione, acceso o spento.</summary>
        public static void Toggle(FieldPainter p, DesignField c, bool on)
        {
            var b = c.Box;
            bool round = c.Kind == DesignFieldKind.Radio;
            p.Frame(b, c.Props, round);
            if (!on) return;
            double s = Math.Min(b.Width, b.Height);
            var inner = new PageRect(b.X + (b.Width - s) / 2 + s * 0.2, b.Y + (b.Height - s) / 2 + s * 0.2, s * 0.6, s * 0.6);
            Symbol(p, c.Props.Check, inner, c.Props.TextColor);
        }

        /// <summary>Il segno nel riquadro (vettoriale: non servono caratteri speciali).</summary>
        public static void Symbol(FieldPainter p, CheckStyle style, PageRect r, Argb color)
        {
            p.FillColor(color);
            p.StrokeColor(color);
            double x = r.X, y = r.Y, w = r.Width, h = r.Height;
            switch (style)
            {
                case CheckStyle.Check:
                    p.Op($"{N(Math.Max(0.8, w * 0.14))} w 1 J 1 j");
                    p.Op($"{N(x + w * 0.05)} {N(y + h * 0.55)} m {N(x + w * 0.38)} {N(y + h * 0.88)} l {N(x + w * 0.95)} {N(y + h * 0.12)} l S");
                    break;
                case CheckStyle.Cross:
                    p.Op($"{N(Math.Max(0.8, w * 0.14))} w 1 J");
                    p.Op($"{N(x + w * 0.1)} {N(y + h * 0.1)} m {N(x + w * 0.9)} {N(y + h * 0.9)} l S");
                    p.Op($"{N(x + w * 0.9)} {N(y + h * 0.1)} m {N(x + w * 0.1)} {N(y + h * 0.9)} l S");
                    break;
                case CheckStyle.Circle:
                    p.Ellipse(new PageRect(x + w * 0.1, y + h * 0.1, w * 0.8, h * 0.8), "f");
                    break;
                case CheckStyle.Square:
                    p.Op($"{N(x + w * 0.1)} {N(y + h * 0.1)} {N(w * 0.8)} {N(h * 0.8)} re f");
                    break;
                case CheckStyle.Diamond:
                    p.Op($"{N(x + w / 2)} {N(y)} m {N(x + w)} {N(y + h / 2)} l {N(x + w / 2)} {N(y + h)} l {N(x)} {N(y + h / 2)} l f");
                    break;
                case CheckStyle.Star:
                {
                    var pts = new List<string>();
                    for (int i = 0; i < 10; i++)
                    {
                        double angle = -Math.PI / 2 + i * Math.PI / 5;
                        double radius = i % 2 == 0 ? w / 2 : w / 5;
                        pts.Add($"{N(x + w / 2 + radius * Math.Cos(angle))} {N(y + h / 2 + radius * Math.Sin(angle))}");
                    }
                    p.Op(pts[0] + " m " + string.Join(" ", pts.Skip(1).Select(s => s + " l")) + " f");
                    break;
                }
            }
        }

        /// <summary>Stringa PDF in WinAnsi (i caratteri che non ci sono diventano "?").</summary>
        public static string Literal(string text)
        {
            var sb = new StringBuilder("(");
            foreach (char ch in text)
            {
                int code = ch switch
                {
                    '€' => 0x80, '‚' => 0x82, '„' => 0x84, '…' => 0x85, '‘' => 0x91, '’' => 0x92, '“' => 0x93, '”' => 0x94,
                    '•' => 0x95, '–' => 0x96, '—' => 0x97, '™' => 0x99,
                    _ when ch < 256 && (ch < 0x80 || ch > 0x9F) => ch,
                    _ => '?',
                };
                if (code is '(' or ')' or '\\') sb.Append('\\').Append((char)code);
                else if (code < 32) sb.Append(' ');
                else sb.Append((char)code);
            }
            return sb.Append(')').ToString();
        }
    }
}

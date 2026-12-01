using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DockPDF.Engine;
using PdfSharp.Drawing;
using PdfSharp.Pdf;
using SkiaSharp;

namespace DockPDF.Checks
{
    internal static partial class Program
    {
        /// <summary>Un modulo "stampato": etichette con trattini bassi, puntini e quadratini, senza campi.</summary>
        internal static string MakePrintedForm(string folder)
        {
            var path = Path.Combine(folder, "modulo-stampato.pdf");
            using var doc = new PdfDocument();
            var page = doc.AddPage();
            page.Width = XUnit.FromPoint(595);
            page.Height = XUnit.FromPoint(842);
            using (var gfx = XGraphics.FromPdfPage(page))
            {
                var font = new XFont("Arial", 12);
                gfx.DrawString("Domanda di iscrizione", new XFont("Arial", 18), XBrushes.Black, new XPoint(60, 80));
                gfx.DrawString("Nome: ____________________   Cognome: ____________________", font, XBrushes.Black, new XPoint(60, 140));
                gfx.DrawString("Indirizzo email: ..................................................", font, XBrushes.Black, new XPoint(60, 180));
                gfx.DrawString("□ Accetto le condizioni", font, XBrushes.Black, new XPoint(60, 220));
            }
            doc.Save(path);
            return path;
        }

        private static void CheckFormDesignEngine(string work)
        {
            var path = MakeSample(work, "da-preparare.pdf", 2);
            var output = Path.Combine(work, "modulo-preparato.pdf");
            var kinds = Enum.GetValues<DesignFieldKind>();
            var design = new List<DesignField>();
            double y = 120;
            foreach (var kind in kinds)
            {
                var props = new FieldProps { Tooltip = "Aiuto " + kind };
                props = kind switch
                {
                    DesignFieldKind.Text => props with { Default = "Mario Rossi", Required = true, MaxLength = 30 },
                    DesignFieldKind.ComboBox or DesignFieldKind.ListBox => props with { Options = new[] { "Roma", "Perugia", "Torino" }, Default = "Perugia" },
                    DesignFieldKind.CheckBox => props with { Default = "Sì", Check = CheckStyle.Cross },
                    DesignFieldKind.Button => props with { Caption = "Invia" },
                    DesignFieldKind.Date => props with { DateFormat = "dd/mm/yyyy" },
                    _ => props,
                };
                double h = kind == DesignFieldKind.ListBox ? 50 : kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio ? 14 : 20;
                double w = kind is DesignFieldKind.CheckBox or DesignFieldKind.Radio ? 14 : 200;
                design.Add(new DesignField(DesignField.NewId(), "campo" + kind, kind, 0, new PageRect(80, y, w, h), props));
                y += h + 16;
            }
            // un gruppo di due pulsanti d'opzione
            var radio = design.Single(f => f.Kind == DesignFieldKind.Radio);
            design.Remove(radio);
            design.Add(radio with { Name = "scelta", Props = radio.Props with { Export = "Uno", Default = "Due" } });
            design.Add(radio with { Id = DesignField.NewId(), Name = "scelta", Box = radio.Box with { X = 140 }, Props = radio.Props with { Export = "Due", Default = "Due" } });

            var edits = new EditSet { Design = design };
            PdfEditor.Apply(path, null, edits, output);

            using (var file = PdfFile.Open(output))
            {
                var read = PdfFormDesign.Read(output, null, file);
                Check(read.Count == kinds.Length + 1, $"campi creati e riletti ({read.Count})");
                foreach (var kind in kinds)
                    Check(read.Any(f => f.Kind == kind), $"campo {kind} riletto con il suo tipo");
                var text = read.FirstOrDefault(f => f.Kind == DesignFieldKind.Text);
                Check(text is { Name: "campoText", Props: { Required: true, MaxLength: 30, Tooltip: "Aiuto Text", Default: "Mario Rossi" } }
                      && Math.Abs(text.Box.X - 80) < 0.5 && Math.Abs(text.Box.Y - 120) < 0.5, $"proprietà del campo di testo ({text?.Props.MaxLength}, {text?.Box})");
                var combo = read.FirstOrDefault(f => f.Kind == DesignFieldKind.ComboBox);
                Check(combo != null && combo.Props.Options.SequenceEqual(new[] { "Roma", "Perugia", "Torino" }), "voci dell'elenco a discesa");
                var check = read.FirstOrDefault(f => f.Kind == DesignFieldKind.CheckBox);
                Check(check is { Props: { Check: CheckStyle.Cross, Export: "Si" } }, $"casella con la croce e valore senza accento ({check?.Props.Export})");
                Check(read.Count(f => f.Name == "scelta" && f.Kind == DesignFieldKind.Radio) == 2, "due pulsanti d'opzione nello stesso gruppo");
                Check(read.FirstOrDefault(f => f.Kind == DesignFieldKind.Date)?.Props.DateFormat == "dd/mm/yyyy", "campo data con il formato");
                Check(read.FirstOrDefault(f => f.Kind == DesignFieldKind.Button)?.Props.Caption == "Invia", "pulsante con la scritta");

                // compilazione: i campi nuovi si compilano come quelli di prima
                var fields = PdfForms.Read(output, null, file);
                Check(fields.FirstOrDefault(f => f.Name == "campoText")?.Value == "Mario Rossi", "valore iniziale nel campo di testo");
                Check(fields.FirstOrDefault(f => f.Name == "campoCheckBox")?.Value == "true", "casella spuntata all'inizio");
                Check(fields.FirstOrDefault(f => f.Name == "scelta")?.Value == "Due", "pulsante d'opzione scelto all'inizio");
                // l'aspetto si vede: il testo è nella pagina disegnata
                using var bmp = file.Render(0, 595);
                bool ink = false;
                for (int x = 82; x < 160 && !ink; x++)
                    for (int yy = 122; yy < 138 && !ink; yy++)
                        ink |= IsInk(bmp.GetPixel(x, yy));
                Check(ink, "il valore del campo di testo si vede nella pagina");
            }

            // ---- modifica: spostare, cambiare, togliere
            string moved = Path.Combine(work, "modulo-cambiato.pdf");
            using (var file = PdfFile.Open(output))
            {
                var original = PdfFormDesign.Read(output, null, file);
                var current = original.ToList();
                int t = current.FindIndex(f => f.Kind == DesignFieldKind.Text);
                current[t] = current[t] with { Box = current[t].Box with { X = 300 }, Props = current[t].Props with { Tooltip = "Nuovo aiuto", Align = FieldAlign.Right } };
                current.RemoveAll(f => f.Kind == DesignFieldKind.Button);
                PdfEditor.Apply(output, null, new EditSet { OriginalDesign = original, Design = current }, moved);
            }
            using (var file = PdfFile.Open(moved))
            {
                var read = PdfFormDesign.Read(moved, null, file);
                var text = read.FirstOrDefault(f => f.Kind == DesignFieldKind.Text);
                Check(text != null && Math.Abs(text.Box.X - 300) < 0.5 && text.Props.Tooltip == "Nuovo aiuto" && text.Props.Align == FieldAlign.Right, "campo spostato e cambiato");
                Check(!read.Any(f => f.Kind == DesignFieldKind.Button) && read.Count == kinds.Length, "pulsante tolto dal modulo");
                Check(PdfForms.Read(moved, null, file).FirstOrDefault(f => f.Name == "campoText")?.Value == "Mario Rossi", "il valore resta dopo la modifica");
            }

            // ---- appiattire
            var flat = PdfFormData.Flatten(File.ReadAllBytes(moved), fields: true, comments: false);
            using (var file = PdfFile.Open(flat, "piatto"))
            {
                Check(PdfFormDesign.Read(flat, file).Count == 0, "appiattito: niente più campi");
                using var bmp = file.Render(0, 595);
                bool ink = false;
                for (int x = 300; x < 500 && !ink; x++)
                    for (int yy = 122; yy < 138 && !ink; yy++)
                        ink |= IsInk(bmp.GetPixel(x, yy));
                Check(ink, "appiattito: il valore resta disegnato nella pagina");
            }

            // ---- dati: XFDF avanti e indietro, CSV
            var xfdf = Path.Combine(work, "dati.xfdf");
            PdfFormData.ExportXfdf(xfdf, "modulo.pdf", new[] { ("campoText", "Anna Bianchi"), ("indirizzo.citta", "Perugia"), ("note", "riga 1\nriga 2") });
            var data = PdfFormData.ReadData(xfdf);
            Check(data.GetValueOrDefault("campoText") == "Anna Bianchi" && data.GetValueOrDefault("indirizzo.citta") == "Perugia" && data.GetValueOrDefault("note") == "riga 1\nriga 2",
                $"XFDF scritto e riletto ({data.Count} valori)");
            var fdf = Path.Combine(work, "dati.fdf");
            File.WriteAllText(fdf, "%FDF-1.2\n1 0 obj\n<< /FDF << /Fields [ << /T (nome) /V (Luca \\(Lu\\)) >> << /V /Si /T (accetto) >> ] >> >>\nendobj\ntrailer\n<< /Root 1 0 R >>\n%%EOF\n");
            var fdfData = PdfFormData.ReadData(fdf);
            Check(fdfData.GetValueOrDefault("nome") == "Luca (Lu)" && fdfData.GetValueOrDefault("accetto") == "Si", $"FDF letto ({fdfData.Count} valori)");
            var csv = Path.Combine(work, "dati.csv");
            int rows = PdfFormData.MergeCsv(new[] { output, xfdf }, csv);
            var lines = File.ReadAllText(csv).Split("\r\n");
            Check(rows == 2 && lines[0].Contains("campoText") && lines[1].Contains("Mario Rossi") && lines[2].Contains("Anna Bianchi") && lines[2].Contains("\"riga 1\nriga 2\""),
                $"CSV con due moduli ({rows} righe)");

            // ---- rilevare i campi
            var printed = MakePrintedForm(work);
            using (var file = PdfFile.Open(printed))
            {
                var found = PdfFormData.Detect(file, 0);
                var labels = string.Join(", ", found.Select(f => $"{f.Kind}:{f.Label}")) + " | " + file.Text(0).Replace("\n", " / ");
                Check(found.Count(f => f.Kind == DesignFieldKind.Text) == 3, $"tre campi di testo trovati ({labels})");
                Check(found.Any(f => f.Label == "Nome") && found.Any(f => f.Label == "Cognome") && found.Any(f => f.Label == "Indirizzo email"), "nomi presi dalle etichette");
                var nome = found.FirstOrDefault(f => f.Label == "Nome");
                Check(nome.Box.Width > 80 && nome.Box.Height >= 10 && nome.Box.Bottom > 128 && nome.Box.Bottom < 146, $"riquadro sopra i trattini ({nome.Box})");
                Check(found.Any(f => f.Kind == DesignFieldKind.CheckBox), $"casella trovata dal quadratino ({labels})");
            }
        }

        private static void CheckSignEngine(string work)
        {
            // ---- ID digitale fatto da sé, poi firma nel campo firma vuoto
            var pfx = Path.Combine(work, "mio-id.pfx");
            using (var created = DigitalSigning.CreateId("Mario Rossi", "mario@example.com", "Prove", "segreta", pfx))
                Check(created.HasPrivateKey && DigitalSigning.DisplayName(created) == "Mario Rossi" && File.Exists(pfx), "ID digitale creato e salvato");
            using var cert = DigitalSigning.LoadPfx(pfx, "segreta");
            Check(DigitalSigning.DisplayName(cert) == "Mario Rossi", "ID digitale riaperto con la password");

            var path = MakeSample(work, "con-campo-firma.pdf", 1);
            var withField = Path.Combine(work, "con-campo-firma-pronto.pdf");
            var field = new DesignField(DesignField.NewId(), "FirmaCliente", DesignFieldKind.Signature, 0, new PageRect(300, 600, 200, 60), new FieldProps());
            PdfEditor.Apply(path, null, new EditSet { Design = new[] { field } }, withField);
            using (var file = PdfFile.Open(withField))
                Check(PdfFormDesign.Read(withField, null, file).SingleOrDefault() is { Kind: DesignFieldKind.Signature, Signed: false }, "campo firma vuoto");
            var signed = Path.Combine(work, "firmato-nel-campo.pdf");
            PdfEditor.Apply(withField, null, new EditSet(), signed, new DigitalSignRequest(cert, "Approvo", FieldName: "FirmaCliente"));
            var checks = DigitalSigning.Verify(signed);
            Check(checks.Count == 1 && checks[0].Valid && checks[0].CoversWholeFile && checks[0].Signer == "Mario Rossi", $"firmato nel campo ({checks.Count} firme)");
            using (var file = PdfFile.Open(signed))
            {
                var fields = PdfFormDesign.Read(signed, null, file);
                var sig = fields.FirstOrDefault(f => f.Kind == DesignFieldKind.Signature);
                Check(fields.Count(f => f.Kind == DesignFieldKind.Signature) == 1 && sig is { Signed: true } && Math.Abs(sig.Box.X - 300) < 1 && Math.Abs(sig.Box.Y - 600) < 1,
                    $"la firma ha preso il posto del campo ({sig?.Box})");
            }

            // ---- Compila e firma: segni e sigla
            var marks = Path.Combine(work, "compila-e-firma.pdf");
            var edits = new EditSet();
            edits.Items.Add(new SymbolItem(0, new PageRect(100, 100, 20, 20), SymbolKind.Check, Argb.FromRgb(0, 0, 255)));
            edits.Items.Add(new SymbolItem(0, new PageRect(150, 100, 20, 20), SymbolKind.Cross, Argb.FromRgb(0, 0, 255)));
            edits.Items.Add(new SymbolItem(0, new PageRect(200, 100, 20, 20), SymbolKind.Dot, Argb.FromRgb(0, 0, 255)));
            edits.Items.Add(new SymbolItem(0, new PageRect(250, 108, 80, 4), SymbolKind.Line, Argb.FromRgb(0, 0, 255)));
            edits.Items.Add(new SignatureItem(0, new PageRect(100, 160, 60, 30), new HandSignature { TypedName = "MR", Initials = true, Color = Argb.FromRgb(0, 0, 255) }));
            PdfEditor.Apply(path, null, edits, marks);
            using (var file = PdfFile.Open(marks))
            {
                Check(IsBlue(Pixel(file, 0, 210, 110)), "punto disegnato");
                bool ink(double x0, double y0, double x1, double y1)
                {
                    using var bmp = file.Render(0, 595);
                    for (int x = (int)x0; x < x1; x++)
                        for (int yy = (int)y0; yy < y1; yy++)
                            if (bmp.GetPixel(x, yy) is var c && c.Blue > 150 && c.Red < 120) return true;
                    return false;
                }
                Check(ink(100, 100, 120, 120) && ink(150, 100, 170, 120), "spunta e croce disegnate");
                Check(ink(100, 160, 160, 190), "sigla disegnata");
                Check(ink(260, 106, 320, 114), "linea disegnata");
            }
        }
    }
}

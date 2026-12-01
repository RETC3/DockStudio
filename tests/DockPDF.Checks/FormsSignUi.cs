using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Avalonia.Headless;
using Avalonia.Input;
using DockPDF.Engine;
using DockPDF.Views;

namespace DockPDF.Checks
{
    internal static partial class Program
    {
        /// <summary>
        /// Moduli e firma nella finestra: preparare un modulo col mouse (campi nuovi, spostati, proprietà, rilevati
        /// da soli), salvarlo e compilarlo, dati esportati e importati, appiattire, Compila e firma (segni, data,
        /// sigla), pannello Firme e finestre.
        /// </summary>
        private static void CheckFormsSignUi(MainWindow window, string work, string suffix)
        {
            SignatureStore.OverridePath = Path.Combine(work, "firme-moduli.json");
            File.Delete(SignatureStore.OverridePath);
            var path = Path.Combine(work, $"moduli-{suffix}.pdf");
            File.Copy(MakePrintedForm(work), path, true);
            window.OpenFiles(new[] { path });
            WaitFor(() => window.Current is EditorWorkspace { HasDocument: true } e && e.FilePath == path && e.Pages.FirstOrDefault()?.HasImage == true);
            var editor = (EditorWorkspace)window.Current!;
            editor.FitWidth();
            editor.GoToPage(0);
            Pump(20);
            var page0 = editor.Pages.First();
            Avalonia.Point At(double x, double y) => Avalonia.VisualExtensions.TranslatePoint(page0, new Avalonia.Point(x * editor.Zoom, y * editor.Zoom), window)!.Value;
            void Drag(params (double X, double Y)[] points)
            {
                window.MouseDown(At(points[0].X, points[0].Y), MouseButton.Left, RawInputModifiers.None);
                foreach (var p in points.Skip(1)) window.MouseMove(At(p.X, p.Y), RawInputModifiers.LeftMouseButton);
                var last = points[^1];
                window.MouseUp(At(last.X, last.Y), MouseButton.Left, RawInputModifiers.None);
                Pump(3);
            }

            // ---- preparare il modulo
            window.OpenFormMode();
            Pump(5);
            Check(window.Mode == ToolMode.Form && editor.ActiveTool == EditTool.FormSelect, "modalità Prepara un modulo");
            int detected = 0;
            Wait(editor.DetectFieldsAsync().ContinueWith(t => detected = t.Result));
            Check(detected >= 4 && editor.DesignFields.Any(f => f.Name == "Nome") && editor.DesignFields.Any(f => f.Kind == DesignFieldKind.CheckBox), $"campi rilevati dal modulo stampato ({detected})");

            editor.SetTool(EditTool.FieldText);
            Drag((300, 260), (380, 270), (460, 282));
            var drawn = editor.DesignFields.LastOrDefault();
            Check(drawn is { Kind: DesignFieldKind.Text } && Math.Abs(drawn.Box.X - 300) < 1 && Math.Abs(drawn.Box.Width - 160) < 1 && drawn.Name.Length > 0,
                $"campo di testo disegnato col mouse ({drawn?.Name}, {drawn?.Box})");
            editor.SetTool(EditTool.FieldRadio);
            Drag((60, 320));
            Drag((140, 320));
            var radios = editor.DesignFields.Where(f => f.Kind == DesignFieldKind.Radio).ToList();
            Check(radios.Count == 2 && radios[0].Name == radios[1].Name && radios[0].Props.Export != radios[1].Props.Export, "due pulsanti d'opzione nello stesso gruppo");
            editor.SetTool(EditTool.FieldCombo);
            Drag((60, 360), (200, 380));
            editor.SetTool(EditTool.FieldSignature);
            Drag((300, 360), (480, 400));
            Check(editor.DesignFields.Any(f => f.Kind == DesignFieldKind.ComboBox) && editor.DesignFields.Any(f => f.Kind == DesignFieldKind.Signature), "elenco e campo firma aggiunti");

            // scegliere e spostare
            editor.SetTool(EditTool.FormSelect);
            Drag((310, 270), (330, 290), (350, 310));
            var movedField = editor.DesignFields.First(f => f.Id == drawn!.Id);
            Check(editor.SelectedFieldId == drawn!.Id && Math.Abs(movedField.Box.X - 340) < 1 && Math.Abs(movedField.Box.Y - 300) < 1, $"campo scelto e spostato ({movedField.Box})");
            editor.Undo();
            Check(Math.Abs(editor.DesignFields.First(f => f.Id == drawn.Id).Box.X - 300) < 1, "annullato lo spostamento del campo");
            Pump(10);
            Save(window, "moduli-prepara-" + suffix);

            // proprietà
            var props = new FieldWindow(editor.DesignFields.First(f => f.Kind == DesignFieldKind.ComboBox), editor.DesignFields.Select(f => f.Name).ToHashSet());
            props.Show(window);
            Pump(5);
            props.Set(name: "Citta", tooltip: "La città di residenza", options: "Roma\nPerugia\nTorino", required: true);
            var changed = props.Result();
            Check(changed is { Name: "Citta", Props: { Required: true, Tooltip: "La città di residenza" } } && changed.Props.Options.Count == 3, "finestra Proprietà del campo");
            Save(props, "moduli-proprieta-" + suffix);
            props.Close();
            if (changed != null) editor.UpdateField(changed);
            var taken = new FieldWindow(drawn, new[] { "Citta" });
            taken.Set(name: "Citta");
            Check(taken.Result() == null, "un nome già usato non si accetta");
            var nome = editor.DesignFields.First(f => f.Name == "Nome");
            editor.UpdateField(nome with { Props = nome.Props with { Default = "Mario" } });

            // ---- salvare e compilare
            Wait(editor.SaveToAsync(path));
            WaitFor(() => editor.HasDocument && editor.Pages.FirstOrDefault()?.HasImage == true && editor.DesignChanges == 0);
            Check(editor.Fields.Any(f => f.Name == "Citta") && editor.Fields.Any(f => f.Name == "Nome" && f.Value == "Mario"), $"modulo salvato: {editor.Fields.Count} campi da compilare");
            Check(editor.DesignFields.Any(f => f.Kind == DesignFieldKind.Signature && !f.Signed), "campo firma nel file");
            Check(!editor.HasSignatures, "un campo firma vuoto non conta come firma (si salva sul file stesso)");
            window.SetMode(ToolMode.Sign);
            Pump(5);
            Check(editor.ActiveTool is not (EditTool.FormSelect or EditTool.FieldText) && page0 != null, "uscendo dalla preparazione si compila");
            page0 = editor.Pages.First();
            Pump(10);
            Check(editor.Pages.First().FieldsCanvas.Children.Count >= 4, "i campi nuovi si compilano nella pagina");
            editor.SetField("Citta", "Perugia");
            editor.SetField("Cognome", "Rossi");
            var xfdf = Path.Combine(work, $"dati-{suffix}.xfdf");
            Wait(editor.ExportDataAsync(xfdf));
            Check(File.Exists(xfdf) && File.ReadAllText(xfdf).Contains("Perugia"), "dati esportati in XFDF");
            editor.ClearForm();
            Check(editor.FieldValues.GetValueOrDefault("Nome") == "Mario" && editor.FieldValues.GetValueOrDefault("Citta") == "", "Reimposta: valori iniziali");
            int imported = 0;
            Wait(editor.ImportDataAsync(xfdf).ContinueWith(t => imported = t.Result));
            Check(imported >= 3 && editor.FieldValues.GetValueOrDefault("Citta") == "Perugia" && editor.FieldValues.GetValueOrDefault("Cognome") == "Rossi", $"dati importati ({imported})");

            // ---- Compila e firma: segni, data, sigla
            editor.SetTool(EditTool.Check);
            Drag((500, 95));
            editor.SetTool(EditTool.Cross);
            Drag((530, 95));
            editor.SetTool(EditTool.Date);
            Drag((420, 230));
            Check(editor.Items.OfType<SymbolItem>().Count() == 2 && editor.Items.OfType<TextItem>().Any(t => t.Text == DateTime.Now.ToString("d", System.Globalization.CultureInfo.CurrentCulture)),
                "spunta, croce e data di oggi");
            var initials = new SignatureWindow(initials: true);
            initials.Show(window);
            initials.TypeName("M.R.");
            Pump(5);
            var sigla = initials.Result();
            Check(sigla is { Initials: true, TypedName: "M.R." }, "sigla scritta");
            Save(initials, "moduli-sigla-" + suffix);
            initials.Close();
            if (sigla != null)
            {
                SignatureStore.Add(sigla);
                Check(SignatureStore.Load(initials: true).Count == 1 && SignatureStore.Load(initials: false).All(s => !s.Initials), "le sigle si tengono a parte dalle firme");
                editor.UseSignature(sigla);
                Drag((520, 300));
                Check(editor.Items.OfType<SignatureItem>().Any(s => s.Signature.Initials), "sigla messa sulla pagina");
            }
            editor.SetTool(EditTool.Select);
            window.ToolsPanelChanged(window.ActiveDocument!);
            Pump(10);
            Save(window, "moduli-compila-firma-" + suffix);

            // ---- pannello Firme e firma nel campo
            window.ActiveDocument!.ShowPanel(SidePanel.Signatures, toggle: false);
            Pump(5);
            WaitFor(() => window.ActiveDocument!.Panel == SidePanel.Signatures);
            Pump(20);
            Check(editor.EmptySignatureFields(0).Count == 1, "campo firma vuoto da firmare");
            Save(window, "moduli-firme-" + suffix);

            // ---- appiattire
            Wait(editor.FlattenAsync(fields: true, comments: false));
            WaitFor(() => editor.IsWorkingCopy);
            Check(editor.Fields.Count == 0 && editor.DesignFields.Count == 0, "appiattito: niente più campi");
            Check(editor.Document.Text(0).Contains("Perugia") || editor.Pages.First().HasImage, "appiattito: i valori restano nella pagina");
            editor.Undo();
            WaitFor(() => !editor.IsWorkingCopy);
            Check(editor.Fields.Count > 0, "annullato l'appiattimento");

            // ---- finestre
            var flatten = new FlattenWindow(true, true);
            flatten.Show(window);
            Pump(5);
            Save(flatten, "moduli-appiattisci-" + suffix);
            flatten.Close();
            var id = new CreateIdWindow();
            id.Show(window);
            Pump(5);
            Save(id, "moduli-id-digitale-" + suffix);
            id.Close();
            foreach (var kind in Enum.GetValues<DesignFieldKind>().Where(k => k is DesignFieldKind.Text or DesignFieldKind.CheckBox or DesignFieldKind.Date))
            {
                var w = new FieldWindow(new DesignField("x", "Campo", kind, 0, new PageRect(0, 0, 100, 20), new FieldProps()), Array.Empty<string>());
                w.Show(window);
                Pump(5);
                Save(w, $"moduli-proprieta-{FieldWindow.KindKey(kind)}-{suffix}");
                w.Close();
            }

            Wait(editor.LoadAsync(path, confirm: false));
            window.SetMode(ToolMode.AllTools);
            window.ShowHome();
            SignatureStore.OverridePath = null;
        }
    }
}

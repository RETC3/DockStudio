using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DockPost.Engine.Calendars;
using DockPost.Views;
using DockStudio.Core.Localization;

namespace DockPost.Calendars
{
    /// <summary>Nome e colore di un calendario.</summary>
    public sealed class CalendarEditorWindow : OrganizeWindow
    {
        public static readonly string[] Palette = { "#0897A8", "#0078D4", "#6B45C6", "#C239B3", "#D93A3A", "#E8710A", "#B58900", "#2E8B57", "#8E562E", "#5F6B76" };
        private readonly TextBox _name = new();
        private readonly WrapPanel _colors = new() { Orientation = Orientation.Horizontal };

        public string CalendarName => (_name.Text ?? "").Trim();
        public string Color { get; private set; }

        public CalendarEditorWindow(CalendarInfo? calendar, IReadOnlyList<CalendarInfo> all) : base(DockPost.Text.T(calendar == null ? "calendar.newCalendar" : "calendar.edit"))
        {
            Width = 420;
            _name.Text = calendar?.Name ?? "";
            // un calendario nuovo prende il primo colore libero
            Color = calendar?.Color ?? Palette.FirstOrDefault(p => all.All(c => !string.Equals(c.Color, p, StringComparison.OrdinalIgnoreCase))) ?? Palette[0];
            // il nome di un calendario online è quello che ha su Microsoft
            _name.IsEnabled = calendar?.Online != true;
            var palette = Palette.Contains(Color, StringComparer.OrdinalIgnoreCase) ? Palette : Palette.Append(Color).ToArray();
            Color = palette.First(p => string.Equals(p, Color, StringComparison.OrdinalIgnoreCase));
            var error = Text("", "error");
            error.IsVisible = false;
            foreach (var color in palette)
            {
                var b = new Button { Content = MainWindow.Swatch(color, 20), Padding = new Thickness(4), Margin = new Thickness(0, 0, 6, 6), Classes = { "flat" }, Tag = color };
                AutomationProperties.SetName(b, color);
                b.Click += (_, _) => { Color = color; Mark(); };
                _colors.Children.Add(b);
            }
            SetBody(
                Text(Title!, "heading"),
                Labeled(P("categories.name"), _name),
                calendar?.Online == true ? Text(P("online.name"), "muted") : new Panel { IsVisible = false },
                Labeled(P("categories.color"), _colors),
                error,
                Buttons(ButtonFor(P("common.cancel"), () => Close(false)), ButtonFor(P("common.ok"), () =>
                {
                    bool taken = calendar?.Online != true && all.Any(c => c.Id != calendar?.Id && string.Equals(c.Name, CalendarName, StringComparison.CurrentCultureIgnoreCase));
                    if (CalendarName.Length > 0 && !taken) { Close(true); return; }
                    error.Text = P(taken ? "calendar.nameTaken" : "categories.nameMissing");
                    error.IsVisible = true;
                }, accent: true)));
            Mark();
            Opened += (_, _) => _name.Focus();
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Close(false); };
        }

        private void Mark()
        {
            foreach (var b in _colors.Children.OfType<Button>())
            {
                b.BorderThickness = new Thickness((string?)b.Tag == Color ? 2 : 0);
                b.BorderBrush = new SolidColorBrush(AppInfo.Accent);
            }
        }

        internal TextBox NameForChecks => _name;
    }

    /// <summary>Un appuntamento che si ripete: vale per questo solo o per tutta la serie?</summary>
    public sealed class ScopeWindow : OrganizeWindow
    {
        /// <summary>Null se si annulla.</summary>
        public bool? WholeSeries { get; private set; }

        public ScopeWindow(string title, EventItem item) : base(title)
        {
            Width = 460;
            void Pick(bool? whole) { WholeSeries = whole; Close(); }
            SetBody(
                Text(title, "heading"),
                Text(PF("event.scope", item.Title.Length > 0 ? item.Title : P("event.untitled"), EventBlock.Describe(item))),
                Buttons(
                    ButtonFor(P("common.cancel"), () => Pick(null)),
                    ButtonFor(P("event.scopeSeries"), () => Pick(true)),
                    ButtonFor(P("event.scopeOne"), () => Pick(false), accent: true)));
            KeyDown += (_, e) => { if (e.Key == Key.Escape) Pick(null); };
        }

        internal void PickForChecks(bool? whole) { WholeSeries = whole; Close(); }
    }

    /// <summary>Che cosa contiene un file .ics e in quale calendario metterlo.</summary>
    public sealed class IcsWindow : OrganizeWindow
    {
        private sealed record Target(string? Id, string Name) { public override string ToString() => Name; }

        private readonly ComboBox _target = new() { MinWidth = 260 };
        private Button? _import;
        public bool Done { get; private set; }

        private IcsWindow(string message) : base(DockPost.Text.T("ics.importTitle"))
        {
            Width = 460;
            SetBody(Text(Title!, "heading"), Text(message), Buttons(ButtonFor(P("common.close"), Close, accent: true)));
        }

        public static IcsWindow Problem(CalendarFileProblem problem) => new(DockPost.Text.T(problem switch
        {
            CalendarFileProblem.TooBig => "ics.tooBig",
            CalendarFileProblem.TooMany => "ics.tooMany",
            CalendarFileProblem.Empty => "ics.empty",
            _ => "ics.notCalendar",
        }));

        public IcsWindow(CalendarStore store, string text, ImportPreview preview, string fileName) : base(DockPost.Text.T("ics.importTitle"))
        {
            Width = 500;
            var c = Languages.Culture;
            // in un calendario online ogni appuntamento importato partirebbe subito: si importa sul computer
            var calendars = store.Calendars().Where(x => !x.Online).ToList();
            var name = preview.Name is { Length: > 0 } own ? own : fileName;
            if (name.Length == 0) name = P("calendar.default");
            var targets = calendars.Select(x => new Target(x.Id, x.Name)).Append(new Target(null, PF("ics.newCalendar", name))).ToList();
            _target.ItemsSource = targets;
            // chi ripete l'importazione dello stesso calendario ritrova quello di prima
            _target.SelectedItem = targets.FirstOrDefault(t => t.Id != null && string.Equals(t.Name, name, StringComparison.CurrentCultureIgnoreCase)) ?? targets[0];
            var facts = new List<(string, string)> { (P("ics.events"), preview.Events.ToString("N0", c)) };
            if (preview.First is { } first && preview.Last is { } last)
                facts.Add((P("ics.period"), first.ToString("d", c) + (last.Date > first.Date ? " – " + last.ToString("d", c) : "")));
            var body = new List<Control> { Text(Title!, "heading"), Facts(facts.ToArray()) };
            if (preview.Skipped > 0) body.Add(Text(preview.Skipped == 1 ? P("ics.skippedOne") : PF("ics.skipped", preview.Skipped), "muted"));
            if (preview.UnknownZone) body.Add(Text(P("event.unknownZone"), "muted"));
            body.Add(Labeled(P("ics.target"), _target));
            body.Add(Text(P("ics.again"), "muted"));
            var status = Text("", "error");
            status.IsVisible = false;
            body.Add(status);
            _import = ButtonFor(P("ics.import"), async () =>
            {
                _import!.IsEnabled = false;
                try
                {
                    var target = (Target)_target.SelectedItem!;
                    var result = await Task.Run(() =>
                    {
                        var id = target.Id ?? store.AddCalendar(store.Calendars().Any(x => string.Equals(x.Name, name, StringComparison.CurrentCultureIgnoreCase)) ? name + " 2" : name,
                            CalendarEditorWindow.Palette.FirstOrDefault(p => calendars.All(x => x.Color != p)) ?? CalendarEditorWindow.Palette[0]).Id;
                        return store.Import(text, id);
                    });
                    Done = true;
                    SetBody(Text(Title!, "heading"), Text(PF("ics.done", result.Added.ToString("N0", c), result.Updated.ToString("N0", c))), Buttons(ButtonFor(P("common.close"), Close, accent: true)));
                }
                catch (Exception ex)
                {
                    status.Text = PF("calendar.failed", ex.Message);
                    status.IsVisible = true;
                    _import.IsEnabled = true;
                }
            }, accent: true);
            body.Add(Buttons(ButtonFor(P("common.cancel"), Close), _import));
            SetBody(body.ToArray());
        }

        internal Button? ImportForChecks => _import;
        internal ComboBox TargetForChecks => _target;
    }
}

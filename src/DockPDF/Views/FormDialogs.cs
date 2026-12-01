using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using DockPDF.Engine;
using DockStudio.UI.Windows;

namespace DockPDF.Views
{
    /// <summary>
    /// Le proprietà di un campo del modulo: generale (nome, aiuto, obbligatorio, sola lettura), opzioni del tipo
    /// (voci, valore iniziale, formato della data, valore della casella...) e aspetto (colori, testo, allineamento).
    /// ShowDialog&lt;DesignField?&gt; restituisce il campo cambiato, null se si annulla.
    /// </summary>
    public sealed class FieldWindow : DockWindow
    {
        private static readonly uint[] BorderColors = { 0x00000000, 0xFF6B7280, 0xFF111827, 0xFF1E6FE0, 0xFFD32F2F, 0xFF2E7D32 };
        private static readonly uint[] FillColors = { 0x00000000, 0xFFFFFFFF, 0xFFEFF4FF, 0xFFFFF7D6, 0xFFE8F5E9, 0xFFF3F4F6 };
        private static readonly uint[] TextColors = { 0xFF000000, 0xFF1B2A6B, 0xFF1E6FE0, 0xFFD32F2F, 0xFF2E7D32 };

        private readonly DesignField _field;
        private readonly IReadOnlyCollection<string> _otherNames;
        private readonly TextBox _name = new();
        private readonly TextBox _tooltip = new();
        private readonly CheckBox _required = new();
        private readonly CheckBox _readOnly = new();
        private readonly CheckBox _multiline = new();
        private readonly CheckBox _editable = new();
        private readonly CheckBox _multiSelect = new();
        private readonly CheckBox _checkedDefault = new();
        private readonly NumericUpDown _maxLength;
        private readonly NumericUpDown _fontSize;
        private readonly TextBox _options = new() { AcceptsReturn = true, Height = 96, TextWrapping = Avalonia.Media.TextWrapping.NoWrap };
        private readonly TextBox _default = new();
        private readonly TextBox _export = new();
        private readonly TextBox _caption = new();
        private readonly ComboBox _dateFormat = new() { Width = 200 };
        private readonly ComboBox _align = new() { Width = 200 };
        private readonly ComboBox _check = new() { Width = 200 };
        private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        private Argb _border;
        private Argb _fill;
        private Argb _text;

        private static readonly string[] DateFormats = { "dd/mm/yyyy", "d/m/yyyy", "dd-mm-yyyy", "dd.mm.yyyy", "yyyy-mm-dd", "mm/dd/yyyy", "d mmmm yyyy" };

        public FieldWindow(DesignField field, IReadOnlyCollection<string> otherNames) : base(AppInfo.Branding)
        {
            _field = field;
            _otherNames = otherNames;
            var p = field.Props;
            Title = Dialogs.LF("field.propertiesTitle", Dialogs.L("field.kind." + KindKey(field.Kind)));
            Icon = AppInfo.Icon;
            Width = 520;
            _border = p.Border;
            _fill = p.Fill;
            _text = p.TextColor;

            _name.Text = field.Name;
            _tooltip.Text = p.Tooltip;
            _tooltip.PlaceholderText = Dialogs.L("field.tooltipPlaceholder");
            _required.Content = Dialogs.L("field.required");
            _required.IsChecked = p.Required;
            _readOnly.Content = Dialogs.L("field.readOnly");
            _readOnly.IsChecked = p.ReadOnly;
            _multiline.Content = Dialogs.L("field.multiline");
            _multiline.IsChecked = p.Multiline;
            _editable.Content = Dialogs.L("field.editable");
            _editable.IsChecked = p.Editable;
            _multiSelect.Content = Dialogs.L("field.multiSelect");
            _multiSelect.IsChecked = p.MultiSelect;
            _checkedDefault.Content = Dialogs.L("field.checkedDefault");
            _checkedDefault.IsChecked = p.Default.Length > 0 && p.Default != "Off";
            _maxLength = Dialogs.Number(p.MaxLength, 0, 9999);
            _fontSize = Dialogs.Number(p.FontSize, 0, 72, 1, "0.#");
            ToolTip.SetTip(_fontSize, Dialogs.L("field.fontSizeTip"));
            _options.Text = string.Join("\n", p.Options);
            _default.Text = p.Default;
            _export.Text = p.Export;
            _caption.Text = p.Caption;
            _dateFormat.ItemsSource = DateFormats.Contains(p.DateFormat) ? DateFormats : DateFormats.Prepend(p.DateFormat).ToArray();
            _dateFormat.SelectedItem = p.DateFormat;
            _align.ItemsSource = new[] { Dialogs.L("field.alignLeft"), Dialogs.L("field.alignCenter"), Dialogs.L("field.alignRight") };
            _align.SelectedIndex = (int)p.Align;
            _check.ItemsSource = Enum.GetValues<CheckStyle>().Select(c => Dialogs.L("field.check." + c.ToString().ToLowerInvariant())).ToArray();
            _check.SelectedIndex = (int)p.Check;
            _name.IsReadOnly = field.Signed;

            var body = new List<Control>
            {
                Text(Title, "heading"),
                Dialogs.Label(Dialogs.L("field.name")), _name,
                Dialogs.Label(Dialogs.L("field.tooltip")), _tooltip,
                Dialogs.Row(18, _required, _readOnly),
            };
            switch (field.Kind)
            {
                case DesignFieldKind.Text:
                    body.Add(Dialogs.Label(Dialogs.L("field.default")));
                    body.Add(_default);
                    body.Add(_multiline);
                    body.Add(Dialogs.Row(8, Dialogs.Label(Dialogs.L("field.maxLength")), _maxLength));
                    break;
                case DesignFieldKind.Date:
                    body.Add(Dialogs.Row(8, Dialogs.Label(Dialogs.L("field.dateFormat")), _dateFormat));
                    body.Add(Dialogs.Label(Dialogs.L("field.dateHint"), "muted"));
                    break;
                case DesignFieldKind.ComboBox:
                case DesignFieldKind.ListBox:
                    body.Add(Dialogs.Label(Dialogs.L("field.options")));
                    body.Add(_options);
                    body.Add(Dialogs.Label(Dialogs.L("field.defaultOption")));
                    body.Add(_default);
                    body.Add(field.Kind == DesignFieldKind.ComboBox ? _editable : _multiSelect);
                    break;
                case DesignFieldKind.CheckBox:
                case DesignFieldKind.Radio:
                    body.Add(Dialogs.Label(Dialogs.L(field.Kind == DesignFieldKind.Radio ? "field.exportRadio" : "field.export")));
                    body.Add(_export);
                    body.Add(_checkedDefault);
                    body.Add(Dialogs.Row(8, Dialogs.Label(Dialogs.L("field.checkStyle")), _check));
                    break;
                case DesignFieldKind.Button:
                    body.Add(Dialogs.Label(Dialogs.L("field.caption")));
                    body.Add(_caption);
                    break;
                case DesignFieldKind.Signature:
                    body.Add(Dialogs.Label(Dialogs.L("field.signatureHint"), "muted"));
                    break;
            }
            body.Add(Text(Dialogs.L("field.appearance"), "heading"));
            body.Add(Dialogs.Row(8, Dialogs.Label(Dialogs.L("field.border")), Dialogs.Swatches(BorderColors, Pick(BorderColors, _border), c => _border = new Argb(c))));
            body.Add(Dialogs.Row(8, Dialogs.Label(Dialogs.L("field.fill")), Dialogs.Swatches(FillColors, Pick(FillColors, _fill), c => _fill = new Argb(c))));
            if (field.Kind is not DesignFieldKind.Signature)
            {
                body.Add(Dialogs.Row(8, Dialogs.Label(Dialogs.L("field.textColor")), Dialogs.Swatches(TextColors, Pick(TextColors, _text), c => _text = new Argb(c))));
                if (field.Kind is not (DesignFieldKind.CheckBox or DesignFieldKind.Radio))
                {
                    body.Add(Dialogs.Row(8, Dialogs.Label(Dialogs.L("field.fontSize")), _fontSize));
                    body.Add(Dialogs.Row(8, Dialogs.Label(Dialogs.L("field.align")), _align));
                }
            }
            body.Add(_error);
            body.Add(Buttons(ButtonFor(Dialogs.L("common.cancel"), () => Close(null)), ButtonFor(Dialogs.L("common.ok"), Confirm, accent: true)));
            SetBody(body.ToArray());
            _name.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Confirm(); e.Handled = true; } };
        }

        private static uint Pick(uint[] colors, Argb current) => colors.Contains(current.Value) ? current.Value : current.A == 0 ? 0u : colors[1];

        internal static string KindKey(DesignFieldKind kind) => kind switch
        {
            DesignFieldKind.CheckBox => "checkBox",
            DesignFieldKind.ComboBox => "comboBox",
            DesignFieldKind.ListBox => "listBox",
            _ => kind.ToString().ToLowerInvariant(),
        };

        /// <summary>Il campo con i valori della finestra (null se il nome non va bene).</summary>
        internal DesignField? Result()
        {
            string name = (_name.Text ?? "").Trim();
            if (name.Length == 0 || name.Contains('.'))
            {
                ShowError(Dialogs.L("field.badName"));
                return null;
            }
            // i pulsanti d'opzione dello stesso gruppo hanno lo stesso nome; gli altri campi no
            if (name != _field.Name && _field.Kind != DesignFieldKind.Radio && _otherNames.Contains(name))
            {
                ShowError(Dialogs.LF("field.nameTaken", name));
                return null;
            }
            var options = (_options.Text ?? "").Replace("\r", "").Split('\n').Select(o => o.Trim()).Where(o => o.Length > 0).ToList();
            string defaultValue = _field.Kind switch
            {
                DesignFieldKind.CheckBox => _checkedDefault.IsChecked == true ? "Sì" : "",
                DesignFieldKind.Radio => _checkedDefault.IsChecked == true ? (_export.Text ?? "").Trim() : "",
                DesignFieldKind.Date or DesignFieldKind.Button or DesignFieldKind.Signature => "",
                _ => (_default.Text ?? "").Trim(),
            };
            var p = _field.Props with
            {
                Tooltip = (_tooltip.Text ?? "").Trim(),
                Required = _required.IsChecked == true,
                ReadOnly = _readOnly.IsChecked == true,
                Multiline = _multiline.IsChecked == true,
                Editable = _editable.IsChecked == true,
                MultiSelect = _multiSelect.IsChecked == true,
                MaxLength = (int)Dialogs.Value(_maxLength),
                FontSize = Dialogs.Value(_fontSize),
                Options = _field.Kind is DesignFieldKind.ComboBox or DesignFieldKind.ListBox ? options : _field.Props.Options,
                Default = defaultValue,
                Export = (_export.Text ?? "").Trim() is { Length: > 0 } export ? export : _field.Props.Export,
                Caption = _caption.Text ?? "",
                DateFormat = _dateFormat.SelectedItem as string ?? _field.Props.DateFormat,
                Align = (FieldAlign)Math.Max(0, _align.SelectedIndex),
                Check = (CheckStyle)Math.Max(0, _check.SelectedIndex),
                Border = _border,
                Fill = _fill,
                TextColor = _text,
            };
            if (p.SameAs(_field.Props)) p = _field.Props;
            return _field with { Name = name, Props = p };
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.IsVisible = true;
        }

        private void Confirm()
        {
            if (Result() is { } field) Close(field);
        }

        /// <summary>Per i controlli automatici.</summary>
        internal void Set(string? name = null, string? tooltip = null, string? options = null, bool? required = null)
        {
            if (name != null) _name.Text = name;
            if (tooltip != null) _tooltip.Text = tooltip;
            if (options != null) _options.Text = options;
            if (required != null) _required.IsChecked = required;
        }
    }

    /// <summary>Cosa appiattire: i campi del modulo, i commenti o tutti e due. ShowDialog&lt;(bool, bool)?&gt;.</summary>
    public sealed class FlattenWindow : DockWindow
    {
        private readonly CheckBox _fields = new() { IsChecked = true };
        private readonly CheckBox _comments = new() { IsChecked = false };

        public FlattenWindow(bool hasFields, bool hasComments) : base(AppInfo.Branding)
        {
            Title = Dialogs.L("flatten.title");
            Icon = AppInfo.Icon;
            Width = 460;
            _fields.Content = Dialogs.L("flatten.fields");
            _fields.IsChecked = hasFields || !hasComments;
            _comments.Content = Dialogs.L("flatten.comments");
            _comments.IsChecked = !hasFields && hasComments;
            var ok = ButtonFor(Dialogs.L("flatten.ok"), () => Close(((bool, bool)?)(_fields.IsChecked == true, _comments.IsChecked == true)), accent: true);
            void Sync(object? s, Avalonia.Interactivity.RoutedEventArgs e) => ok.IsEnabled = _fields.IsChecked == true || _comments.IsChecked == true;
            _fields.IsCheckedChanged += Sync;
            _comments.IsCheckedChanged += Sync;
            SetBody(
                Text(Dialogs.L("flatten.title"), "heading"),
                Text(Dialogs.L("flatten.body"), "muted"),
                _fields,
                _comments,
                Text(Dialogs.L("flatten.note"), "muted"),
                Buttons(ButtonFor(Dialogs.L("common.cancel"), () => Close(null)), ok));
        }
    }

    /// <summary>
    /// Crea un ID digitale fatto da sé (file .pfx con password). ShowDialog&lt;X509Certificate2?&gt; restituisce il
    /// certificato pronto per firmare.
    /// </summary>
    public sealed class CreateIdWindow : DockWindow
    {
        private readonly TextBox _name = new();
        private readonly TextBox _email = new();
        private readonly TextBox _organization = new();
        private readonly TextBox _password = new() { PasswordChar = '•' };
        private readonly TextBox _confirm = new() { PasswordChar = '•' };
        private readonly NumericUpDown _years = Dialogs.Number(5, 1, 30);
        private readonly TextBlock _error = new() { Classes = { "error" }, IsVisible = false, TextWrapping = Avalonia.Media.TextWrapping.Wrap };

        public CreateIdWindow() : base(AppInfo.Branding)
        {
            Title = Dialogs.L("digitalId.title");
            Icon = AppInfo.Icon;
            Width = 480;
            _name.Text = Environment.UserName;
            SetBody(
                Text(Dialogs.L("digitalId.title"), "heading"),
                Text(Dialogs.L("digitalId.body"), "muted"),
                Dialogs.Label(Dialogs.L("digitalId.name")), _name,
                Dialogs.Label(Dialogs.L("digitalId.email")), _email,
                Dialogs.Label(Dialogs.L("digitalId.organization")), _organization,
                Dialogs.Label(Dialogs.L("digitalId.password")), _password,
                Dialogs.Label(Dialogs.L("digitalId.confirm")), _confirm,
                Dialogs.Row(8, Dialogs.Label(Dialogs.L("digitalId.years")), _years),
                _error,
                Buttons(ButtonFor(Dialogs.L("common.cancel"), () => Close(null)), ButtonFor(Dialogs.L("digitalId.ok"), async () => await CreateAsync(), accent: true)));
        }

        /// <summary>Il file dell'ultimo ID creato.</summary>
        public string? CreatedPath { get; private set; }

        private async System.Threading.Tasks.Task CreateAsync()
        {
            string name = (_name.Text ?? "").Trim();
            string password = _password.Text ?? "";
            if (name.Length == 0) { ShowError(Dialogs.L("digitalId.noName")); return; }
            if (password.Length < 6) { ShowError(Dialogs.L("digitalId.shortPassword")); return; }
            if (password != _confirm.Text) { ShowError(Dialogs.L("digitalId.mismatch")); return; }
            var type = new Avalonia.Platform.Storage.FilePickerFileType(Dialogs.L("digital.pfxType")) { Patterns = new[] { "*.pfx" } };
            var path = await DockPDF.Views.Pick.SaveFile(this, Dialogs.L("digitalId.saveTitle"), name + ".pfx", type);
            if (path == null) return;
            try
            {
                var cert = await System.Threading.Tasks.Task.Run(() => DigitalSigning.CreateId(name, _email.Text, _organization.Text, password, path, (int)Dialogs.Value(_years)));
                CreatedPath = path;
                Close(cert);
            }
            catch (Exception ex)
            {
                ShowError(Dialogs.LF("result.failed", ex.Message));
            }
        }

        private void ShowError(string message)
        {
            _error.Text = message;
            _error.IsVisible = true;
        }
    }
}

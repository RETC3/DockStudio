using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DockPassword.Engine;
using DockStudio.UI.Windows;

namespace DockPassword.Views
{
    /// <summary>
    /// "Genera password": una password su misura (lunghezza e tipi di carattere) da copiare, con la sua sicurezza.
    /// Non si salva: si incolla nel sito, poi si aggiunge alla tabella.
    /// </summary>
    public sealed class GeneratorWindow : DockWindow
    {
        // Le scelte restano finché DockPassword è aperta (non si salvano su disco).
        private static int _length = 16;
        private static CharSets _sets = CharSets.All;

        private static readonly (CharSets Set, string Key)[] SetKeys =
        {
            (CharSets.Upper, "set.upper"), (CharSets.Lower, "set.lower"), (CharSets.Digits, "set.digits"), (CharSets.Symbols, "set.symbols"),
        };

        private readonly Func<string, bool, bool> _copy;
        private readonly TextBlock _password = new()
        {
            FontSize = 26,
            FontFamily = new FontFamily("Cascadia Mono, Consolas, monospace"),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
        };
        private readonly Border _bar = new() { Height = 8, CornerRadius = new CornerRadius(4), HorizontalAlignment = HorizontalAlignment.Left };
        private readonly Grid _track = new() { Height = 8, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _strength = new() { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _lengthText = new() { FontWeight = FontWeight.SemiBold, MinWidth = 26, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        private readonly Slider _slider;
        private readonly List<(CharSets Set, CheckBox Box)> _boxes = new();
        private readonly TextBlock _status = new() { TextWrapping = TextWrapping.Wrap, Classes = { "muted" } };
        private bool _updating;

        /// <param name="copy">Copia negli appunti (testo, è un segreto); false se non riesce.</param>
        public GeneratorWindow(Func<string, bool, bool> copy) : base(AppInfo.Branding)
        {
            _copy = copy;
            Title = T("generator.title");
            Icon = AppInfo.Icon;
            Topmost = true; // come la tabella, altrimenti ci finirebbe sotto
            Width = 620;

            var again = new Button { Content = "↻", FontSize = 18, Background = Brushes.Transparent, MinWidth = 40, VerticalAlignment = VerticalAlignment.Center };
            again.Click += (_, _) => Regenerate();
            AutomationProperties.SetName(again, T("generator.again"));
            ToolTip.SetTip(again, T("generator.again"));
            var copyButton = ButtonFor(T("generator.copy"), Copy, accent: true);
            copyButton.VerticalAlignment = VerticalAlignment.Center;
            var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
            Place(top, _password, again, copyButton);

            _track.Children.Add(new Border { Height = 8, CornerRadius = new CornerRadius(4), Background = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80)) });
            _track.Children.Add(_bar);
            _track.SizeChanged += (_, _) => ShowStrength();
            var meter = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
            Place(meter, _track, _strength);

            _slider = new Slider
            {
                Minimum = PasswordGenerator.MinLength,
                Maximum = PasswordGenerator.MaxLength,
                Value = _length,
                IsSnapToTickEnabled = true,
                TickFrequency = 1,
                SmallChange = 1,
                LargeChange = 4,
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(_slider, T("generator.length"));
            _slider.PropertyChanged += (_, e) =>
            {
                if (e.Property == RangeBase.ValueProperty) Length = (int)Math.Round(_slider.Value);
            };
            var lengthRow = new Grid { ColumnDefinitions = new ColumnDefinitions("170,Auto,*"), ColumnSpacing = 12 };
            Place(lengthRow, Label(T("generator.length")), _lengthText, _slider);

            // Due per due, allineate: maiuscole e minuscole sopra, numeri e simboli sotto.
            var sets = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 24, RowSpacing = 6 };
            foreach (var (set, key) in SetKeys)
            {
                var box = new CheckBox { Content = T(key), IsChecked = _sets.HasFlag(set) };
                box.IsCheckedChanged += (_, _) => SetChanged();
                Grid.SetColumn(box, _boxes.Count % 2);
                Grid.SetRow(box, _boxes.Count / 2);
                _boxes.Add((set, box));
                sets.Children.Add(box);
            }
            var setsRow = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*"), ColumnSpacing = 12 };
            Place(setsRow, Label(T("generator.sets")), sets);

            var options = new StackPanel { Spacing = 18, Children = { lengthRow, setsRow } };
            SetBody(
                Text(T("generator.title"), "heading"),
                Card(top),
                meter,
                Card(options),
                Text(T("generator.note"), "muted"),
                _status,
                Buttons(ButtonFor(T("close"), Close)));

            KeyDown += (_, e) =>
            {
                if (e.Key != Key.Escape) return;
                e.Handled = true;
                Close();
            };
            ShowLength();
            LockLastBox();
            Regenerate();
        }

        public string Password { get; private set; } = "";

        public Strength Strength => PasswordGenerator.Rate(_length, _sets);

        public string Status => _status.Text ?? "";

        /// <summary>La lunghezza scelta (4–64): cambiarla crea subito una password nuova.</summary>
        public int Length
        {
            get => _length;
            set
            {
                value = Math.Clamp(value, PasswordGenerator.MinLength, PasswordGenerator.MaxLength);
                if (value == _length && Password.Length == value) return;
                _length = value;
                if (Math.Abs(_slider.Value - value) > 0.1) _slider.Value = value;
                ShowLength();
                Regenerate();
            }
        }

        private void SetChanged()
        {
            if (_updating) return;
            var sets = _boxes.Where(b => b.Box.IsChecked == true).Aggregate(CharSets.None, (all, b) => all | b.Set);
            if (sets == CharSets.None) return; // non succede: l'ultima casella accesa è disattivata
            _sets = sets;
            LockLastBox();
            Regenerate();
        }

        /// <summary>Almeno un tipo resta acceso: l'ultima casella accesa non si può spegnere.</summary>
        private void LockLastBox()
        {
            _updating = true;
            int on = _boxes.Count(b => b.Box.IsChecked == true);
            foreach (var (_, box) in _boxes) box.IsEnabled = on > 1 || box.IsChecked != true;
            _updating = false;
        }

        private void Regenerate()
        {
            Password = PasswordGenerator.Create(_length, _sets);
            _password.Text = Password;
            _status.Text = "";
            ShowStrength();
        }

        private void ShowLength() => _lengthText.Text = _length.ToString(System.Globalization.CultureInfo.CurrentCulture);

        private void ShowStrength()
        {
            var strength = Strength;
            var (color, share, key) = strength switch
            {
                Strength.Weak => (Color.Parse("#D6283F"), 0.25, "strength.weak"),
                Strength.Medium => (Color.Parse("#C2660E"), 0.5, "strength.medium"),
                Strength.Good => (Color.Parse("#2B7FD9"), 0.75, "strength.good"),
                _ => (Color.Parse("#16794A"), 1.0, "strength.strong"),
            };
            _bar.Background = new SolidColorBrush(color);
            _bar.Width = Math.Max(0, _track.Bounds.Width * share);
            _strength.Text = T(key);
            _strength.Foreground = new SolidColorBrush(color);
            AutomationProperties.SetName(_track, DockPassword.Text.F("strength", T(key)));
        }

        private void Copy() => _status.Text = T(_copy(Password, true) ? "copied.password" : "copy.failed");

        private static new string T(string key) => DockPassword.Text.T(key);

        private static TextBlock Label(string text) => new() { Text = text, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

        private static void Place(Grid grid, params Control[] controls)
        {
            for (int i = 0; i < controls.Length; i++)
            {
                Grid.SetColumn(controls[i], i);
                grid.Children.Add(controls[i]);
            }
        }
    }
}

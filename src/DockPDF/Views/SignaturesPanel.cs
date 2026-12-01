using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DockPDF.Engine;
using static DockPDF.Text;

namespace DockPDF.Views
{
    /// <summary>
    /// Le firme digitali del documento con la verifica (integra, copre tutto il file, chi ha firmato e quando) e i
    /// campi firma ancora vuoti, con il pulsante per firmarli.
    /// </summary>
    public sealed class SignaturesPanel : StackPanel
    {
        private readonly MainWindow _main;
        private readonly EditorWorkspace _editor;
        private int _request;

        public SignaturesPanel(MainWindow main, EditorWorkspace editor)
        {
            _main = main;
            _editor = editor;
            Spacing = 4;
            Margin = new Thickness(8, 0, 8, 10);
        }

        /// <summary>Le firme lette per ultime (per i controlli automatici).</summary>
        public IReadOnlyList<SignatureCheck> Checks { get; private set; } = Array.Empty<SignatureCheck>();

        public bool Loading { get; private set; }

        public void Rebuild()
        {
            Children.Clear();
            Checks = Array.Empty<SignatureCheck>();
            if (!_editor.HasDocument || _editor.FilePath is not { } path) return;
            int request = ++_request;
            Loading = true;
            Children.Add(BookmarksPanel.Empty(T("signatures.checking")));
            string? password = _editor.Opened?.Password;
            _ = Task.Run(() =>
            {
                try { return DigitalSigning.Verify(path, password); }
                catch (Exception) { return (IReadOnlyList<SignatureCheck>)Array.Empty<SignatureCheck>(); }
            }).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (request != _request) return;
                Loading = false;
                Show(t.IsCompletedSuccessfully ? t.Result : Array.Empty<SignatureCheck>());
            }));
        }

        private void Show(IReadOnlyList<SignatureCheck> checks)
        {
            Checks = checks;
            Children.Clear();
            if (checks.Count == 0) Children.Add(BookmarksPanel.Empty(T("signatures.none")));
            foreach (var c in checks)
            {
                bool good = c.Valid && c.CoversWholeFile;
                var status = new TextBlock
                {
                    Text = !c.Valid ? T("signatures.invalid") : c.CoversWholeFile ? T("signatures.valid") : T("signatures.changedAfter"),
                    Foreground = new SolidColorBrush(good ? Color.FromRgb(0x2E, 0x7D, 0x32) : c.Valid ? Color.FromRgb(0xB2, 0x6A, 0x00) : Color.FromRgb(0xC6, 0x28, 0x28)),
                    FontWeight = FontWeight.SemiBold,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap,
                };
                var card = new Border
                {
                    Padding = new Thickness(10, 8),
                    CornerRadius = new CornerRadius(8),
                    BorderThickness = new Thickness(1),
                    Child = new StackPanel
                    {
                        Spacing = 2,
                        Children =
                        {
                            new TextBlock { Text = c.Signer, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                            new TextBlock
                            {
                                Text = c.SigningTime is { } time ? F("signatures.signedOn", time.ToLocalTime().ToString("g", DockStudio.Core.Localization.Languages.Culture)) : T("signatures.noTime"),
                                Classes = { "muted" }, FontSize = 12,
                            },
                            status,
                        },
                    },
                };
                card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("DockLine"));
                Children.Add(card);
            }
            if (checks.Count > 0) Children.Add(new TextBlock { Text = T("signatures.note"), Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(4, 6, 4, 0) });

            // campi firma vuoti
            var empty = Enumerable.Range(0, _editor.PageCount).SelectMany(_editor.EmptySignatureFields).ToList();
            if (empty.Count > 0)
            {
                Children.Add(new TextBlock { Text = T("signatures.emptyFields"), FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 12, 4, 2) });
                foreach (var field in empty)
                {
                    var go = Ui.Button(T("signatures.signHere"), () =>
                    {
                        _editor.GoToPage(field.Page, field.Box.Y);
                        _main.SetMode(ToolMode.Sign);
                        _ = _editor.AskDigitalSignatureAsync();
                    });
                    var row = new DockPanel { Margin = new Thickness(4, 2) };
                    DockPanel.SetDock(go, Dock.Right);
                    row.Children.Add(go);
                    row.Children.Add(new TextBlock { Text = F("signatures.fieldOnPage", field.Name, field.Page + 1), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
                    Children.Add(row);
                }
            }
            var sign = Ui.Button(T("editor.tool.digital"), () => { _main.SetMode(ToolMode.Sign); _ = _editor.AskDigitalSignatureAsync(); }, accent: checks.Count == 0 && empty.Count == 0);
            sign.Margin = new Thickness(4, 12, 4, 0);
            sign.HorizontalAlignment = HorizontalAlignment.Left;
            Children.Add(sign);
        }
    }
}

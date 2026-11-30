using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ScreenLove.Services;

namespace ScreenLove.Video
{
    /// <summary>
    /// Trascrive il parlato di un video: estrae l'audio, scarica il modello la prima volta
    /// e mostra le frasi con il minuto in cui sono dette. Tutto resta sul PC.
    /// </summary>
    public partial class TranscriptWindow : Window
    {
        private sealed record LanguageItem(string Code, string Name);

        private readonly string _video;
        private readonly ObservableCollection<TranscriptSegment> _segments = new();
        private CancellationTokenSource? _work;
        private bool _loading = true;

        public TranscriptWindow(string video)
        {
            InitializeComponent();
            Services.WindowFit.Apply(this);
            Icon = IconFactory.AppImageSource;
            _video = video;
            Title = "Trascrizione — " + Path.GetFileName(video);
            VideoName.Text = Path.GetFileName(video);
            SegmentList.ItemsSource = _segments;

            ModelBox.ItemsSource = Transcriber.Models;
            ModelBox.SelectedItem = Transcriber.Models.FirstOrDefault(m => m.Id == App.Settings.TranscriptionModel) ?? Transcriber.Models[0];
            var languages = Transcriber.Languages.Select(l => new LanguageItem(l.Code, l.Name)).ToList();
            LanguageBox.ItemsSource = languages;
            LanguageBox.SelectedItem = languages.FirstOrDefault(l => l.Code == App.Settings.TranscriptionLanguage) ?? languages[0];
            TimesBox.IsChecked = App.Settings.TranscriptionTimes;
            _loading = false;
            UpdateIdleState();

            PreviewKeyDown += (_, e) =>
            {
                if (e.Key == Key.C && Keyboard.Modifiers == ModifierKeys.Control && _segments.Count > 0 && SegmentList.IsKeyboardFocusWithin)
                {
                    CopyAll();
                    e.Handled = true;
                }
            };
        }

        private SpeechModel Model => (SpeechModel)ModelBox.SelectedItem;
        private string SpeechLanguage => ((LanguageItem)LanguageBox.SelectedItem).Code;
        private bool Busy => _work != null;

        private void Options_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            App.Settings.TranscriptionModel = Model.Id;
            App.Settings.TranscriptionLanguage = SpeechLanguage;
            App.Settings.Save();
            UpdateIdleState();
        }

        private void Times_Changed(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            App.Settings.TranscriptionTimes = TimesBox.IsChecked == true;
            App.Settings.Save();
        }

        /// <summary>Testi del pulsante e del suggerimento quando non si sta lavorando.</summary>
        private void UpdateIdleState()
        {
            if (Busy) return;
            bool downloaded = Transcriber.IsDownloaded(Model);
            StartButton.Content = downloaded ? (_segments.Count > 0 ? "Trascrivi di nuovo" : "Trascrivi") : "Scarica e trascrivi";
            if (_segments.Count == 0)
            {
                EmptyHint.Text = downloaded
                    ? "Premi Trascrivi: l'audio del video viene riconosciuto sul tuo PC, senza inviarlo a nessuno."
                    : $"La prima volta ScreenLove scarica il modello {Model.Name} ({Model.Size / 1_000_000} MB) da Hugging Face. " +
                      "Poi la trascrizione funziona senza internet e l'audio non lascia mai il tuo PC.";
                EmptyHint.Visibility = Visibility.Visible;
            }
        }

        private async void Start_Click(object sender, RoutedEventArgs e)
        {
            if (Busy)
            {
                _work!.Cancel();
                return;
            }
            await RunAsync();
        }

        private async Task RunAsync()
        {
            var model = Model;
            string language = SpeechLanguage;
            _work = new CancellationTokenSource();
            var cancel = _work.Token;
            string wav = Path.Combine(Path.GetTempPath(), $"ScreenLove-{Guid.NewGuid():N}.wav");

            StartButton.Content = "Annulla";
            ModelBox.IsEnabled = LanguageBox.IsEnabled = false;
            CopyButton.IsEnabled = SaveButton.IsEnabled = false;
            Progress.Visibility = Visibility.Visible;
            Progress.Value = 0;
            _segments.Clear();
            EmptyHint.Visibility = Visibility.Collapsed;
            var watch = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                if (!Transcriber.IsDownloaded(model))
                {
                    SetStatus($"Scaricamento del modello {model.Name}…");
                    await Transcriber.DownloadAsync(model, (done, total) => Dispatcher.BeginInvoke(() =>
                    {
                        Progress.Value = (double)done / total;
                        StatusText.Text = $"Scaricamento del modello {model.Name}… {done / 1_000_000} di {total / 1_000_000} MB";
                    }), cancel);
                }

                SetStatus("Estrazione dell'audio…");
                Progress.Value = 0;
                await AudioExtraction.ExtractForSpeechAsync(_video, wav,
                    p => Dispatcher.BeginInvoke(() => Progress.Value = p), cancel);

                SetStatus("Riconoscimento del parlato…");
                Progress.Value = 0;
                var segments = await Transcriber.TranscribeAsync(wav, model, language,
                    s => Dispatcher.BeginInvoke(() =>
                    {
                        _segments.Add(s);
                        SegmentList.ScrollIntoView(s);
                    }),
                    p => Dispatcher.BeginInvoke(() =>
                    {
                        Progress.Value = p;
                        StatusText.Text = $"Riconoscimento del parlato… {p:P0}";
                    }),
                    cancel);

                // Le frasi arrivano dal thread di lavoro: si allinea l'elenco al risultato finale.
                await Dispatcher.InvokeAsync(() => { });
                if (_segments.Count != segments.Count)
                {
                    _segments.Clear();
                    foreach (var s in segments) _segments.Add(s);
                }

                if (segments.Count == 0)
                {
                    SetStatus("Nessun parlato riconosciuto in questo video.");
                    EmptyHint.Text = "Non ho sentito parole: prova a scegliere la lingua o un modello più preciso.";
                    EmptyHint.Visibility = Visibility.Visible;
                }
                else
                {
                    SetStatus($"{segments.Count} frasi in {watch.Elapsed.TotalSeconds:F0} s · clic su una frase per copiarla");
                }
            }
            catch (OperationCanceledException)
            {
                SetStatus(_segments.Count > 0 ? "Trascrizione interrotta: restano le frasi già riconosciute." : "Annullato.");
            }
            catch (Exception ex)
            {
                SetStatus("Trascrizione non riuscita: " + ex.Message);
            }
            finally
            {
                try { File.Delete(wav); } catch { /* ignorato */ }
                _work.Dispose();
                _work = null;
                Progress.Visibility = Visibility.Collapsed;
                ModelBox.IsEnabled = LanguageBox.IsEnabled = true;
                CopyButton.IsEnabled = SaveButton.IsEnabled = _segments.Count > 0;
                UpdateIdleState();
            }
        }

        private void SetStatus(string text) => StatusText.Text = text;

        private string CurrentText => Transcriber.ToText(_segments, TimesBox.IsChecked == true);

        private void Segment_Click(object sender, MouseButtonEventArgs e)
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is not TranscriptSegment segment) return;
            if (TryCopy(segment.Text))
                SetStatus($"Frase copiata ({segment.Time}).");
        }

        private void Copy_Click(object sender, RoutedEventArgs e) => CopyAll();

        private void CopyAll()
        {
            if (_segments.Count > 0 && TryCopy(CurrentText))
                SetStatus("Trascrizione copiata negli appunti.");
        }

        private bool TryCopy(string text)
        {
            try
            {
                Clipboard.SetText(text);
                return true;
            }
            catch (Exception ex)
            {
                SetStatus("Impossibile copiare: " + ex.Message);
                return false;
            }
        }

        private void Save_Click(object sender, RoutedEventArgs e)
        {
            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                FileName = Path.GetFileNameWithoutExtension(_video) + ".txt",
                InitialDirectory = Path.GetDirectoryName(_video),
                Filter = "Testo (*.txt)|*.txt",
                OverwritePrompt = true,
            };
            if (dlg.ShowDialog(this) != true) return;
            try
            {
                File.WriteAllText(dlg.FileName, CurrentText, new System.Text.UTF8Encoding(true));
                SetStatus("Salvata in " + dlg.FileName);
            }
            catch (Exception ex)
            {
                SetStatus("Salvataggio non riuscito: " + ex.Message);
            }
        }

        private void Close_Click(object sender, RoutedEventArgs e) => Close();

        protected override void OnClosing(CancelEventArgs e)
        {
            _work?.Cancel();
            base.OnClosing(e);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace ScreenLove.Video
{
    /// <summary>Un modello Whisper scaricabile (formato ggml di whisper.cpp, licenza MIT).</summary>
    public sealed record SpeechModel(string Id, string Name, string Description, string FileName, long Size, string Sha256)
    {
        public string DisplayName => $"{Name} · {Size / 1_000_000} MB · {Description}";
    }

    /// <summary>Una frase riconosciuta, con il punto del video in cui comincia e finisce.</summary>
    public sealed record TranscriptSegment(TimeSpan Start, TimeSpan End, string Text)
    {
        public string Time => Transcriber.FormatTime(Start);
    }

    /// <summary>
    /// Trascrizione del parlato, tutta sul PC, con whisper.cpp (Whisper.net).
    /// Il modello si scarica una volta da Hugging Face; le librerie native sono dentro l'exe
    /// e alla prima trascrizione vengono scritte in %LOCALAPPDATA%\ScreenLove\Whisper.
    /// </summary>
    public static class Transcriber
    {
        public static readonly SpeechModel[] Models =
        {
            new("small", "Small", "consigliato", "ggml-small-q5_1.bin", 190_085_487,
                "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb"),
            new("base", "Base", "più veloce, meno preciso", "ggml-base-q5_1.bin", 59_707_625,
                "422f1ae452ade6f30a004d7e5c6a43195e4433bc370bf23fac9cc591f01a8898"),
            new("turbo", "Large v3 Turbo", "il più preciso, lento", "ggml-large-v3-turbo-q5_0.bin", 574_041_195,
                "394221709cd5ad1f40c46e6031ca61bce88931e6e088c188294c6d5a55ffa7e2"),
        };

        /// <summary>Lingue proposte: codice Whisper e nome. "auto" = riconoscimento automatico.</summary>
        public static readonly (string Code, string Name)[] Languages =
        {
            ("auto", "Automatica"), ("it", "Italiano"), ("en", "Inglese"), ("fr", "Francese"),
            ("de", "Tedesco"), ("es", "Spagnolo"), ("pt", "Portoghese"),
        };

        public const string ModelHost = "https://huggingface.co/ggerganov/whisper.cpp/resolve/main/";

        public static string Folder { get; set; } = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenLove", "Whisper");

        public static string ModelPath(SpeechModel model) => Path.Combine(Folder, model.FileName);

        public static bool IsDownloaded(SpeechModel model)
        {
            var info = new FileInfo(ModelPath(model));
            return info.Exists && info.Length == model.Size;
        }

        /// <summary>Scarica il modello e ne controlla l'impronta SHA-256 prima di usarlo.</summary>
        public static async Task DownloadAsync(SpeechModel model, Action<long, long>? progress, CancellationToken cancel)
        {
            Directory.CreateDirectory(Folder);
            string target = ModelPath(model), part = target + ".part";
            try
            {
                using var http = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
                http.DefaultRequestHeaders.UserAgent.ParseAdd("ScreenLove/" + Services.Updater.CurrentVersion);
                using var response = await http.GetAsync(ModelHost + model.FileName, HttpCompletionOption.ResponseHeadersRead, cancel);
                response.EnsureSuccessStatusCode();

                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                await using (var input = await response.Content.ReadAsStreamAsync(cancel))
                await using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, true))
                {
                    var buffer = new byte[1 << 16];
                    long done = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancel)) > 0)
                    {
                        await output.WriteAsync(buffer.AsMemory(0, read), cancel);
                        sha.AppendData(buffer, 0, read);
                        done += read;
                        progress?.Invoke(done, model.Size);
                    }
                }
                string hash = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
                if (hash != model.Sha256 || new FileInfo(part).Length != model.Size)
                    throw new InvalidDataException("Il modello scaricato non è integro: riprova.");
                File.Move(part, target, overwrite: true);
            }
            finally
            {
                try { if (File.Exists(part)) File.Delete(part); } catch { /* ignorato */ }
            }
        }

        private static readonly object NativeLock = new();
        private static bool _nativeReady;

        /// <summary>Scrive le librerie di whisper.cpp (incluse nell'exe) in una cartella e le fa usare a Whisper.net.</summary>
        public static void PrepareNativeLibraries()
        {
            lock (NativeLock)
            {
                if (_nativeReady) return;
                var assembly = typeof(Transcriber).Assembly;
                string version = typeof(WhisperFactory).Assembly.GetName().Version?.ToString(3) ?? "0";
                string arch = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
                // Whisper.net cerca le librerie nella sottocartella runtimes/win-<architettura> accanto a LibraryPath.
                string root = Path.Combine(Folder, "runtime-" + version);
                string dir = Path.Combine(root, "runtimes", "win-" + arch);
                Directory.CreateDirectory(dir);
                const string prefix = "whisper-native/";
                foreach (string name in assembly.GetManifestResourceNames())
                {
                    if (!name.StartsWith(prefix, StringComparison.Ordinal)) continue;
                    string path = Path.Combine(dir, name[prefix.Length..]);
                    using var resource = assembly.GetManifestResourceStream(name)!;
                    if (File.Exists(path) && new FileInfo(path).Length == resource.Length) continue;
                    string temp = path + ".tmp";
                    using (var file = File.Create(temp))
                        resource.CopyTo(file);
                    File.Move(temp, path, overwrite: true);
                }
                string whisper = Path.Combine(dir, "whisper.dll");
                if (!File.Exists(whisper))
                    throw new FileNotFoundException("Le librerie per la trascrizione mancano in questa versione di ScreenLove.");
                RuntimeOptions.LibraryPath = Path.Combine(root, "whisper.dll");
                RuntimeOptions.RuntimeLibraryOrder = new List<RuntimeLibrary> { RuntimeLibrary.Cpu };
                _nativeReady = true;
            }
        }

        /// <summary>Trascrive un WAV PCM 16 kHz mono. Le frasi arrivano una alla volta, man mano che sono pronte.</summary>
        public static async Task<List<TranscriptSegment>> TranscribeAsync(string wav, SpeechModel model, string language,
            Action<TranscriptSegment>? segment, Action<double>? progress, CancellationToken cancel)
        {
            PrepareNativeLibraries();
            var samples = await Task.Run(() => AudioExtraction.ReadPcm16(wav, out _), cancel);
            var result = new List<TranscriptSegment>();

            await Task.Run(async () =>
            {
                using var factory = WhisperFactory.FromPath(ModelPath(model));
                var builder = factory.CreateBuilder()
                    .WithThreads(Math.Clamp(Environment.ProcessorCount - 1, 1, 8))
                    .WithProgressHandler(p => progress?.Invoke(p / 100.0));
                builder = language == "auto" ? builder.WithLanguageDetection() : builder.WithLanguage(language);
                await using var processor = builder.Build();
                await foreach (var s in processor.ProcessAsync(samples, cancel))
                {
                    string text = s.Text.Trim();
                    if (text.Length == 0 || IsNoise(text)) continue;
                    var item = new TranscriptSegment(s.Start, s.End, text);
                    result.Add(item);
                    segment?.Invoke(item);
                }
            }, cancel);
            return result;
        }

        /// <summary>Whisper scrive "[Musica]", "(applausi)" e simili quando non c'è parlato.</summary>
        private static bool IsNoise(string text) =>
            (text.StartsWith('[') && text.EndsWith(']')) || (text.StartsWith('(') && text.EndsWith(')'));

        public static string FormatTime(TimeSpan t) =>
            t.TotalHours >= 1 ? t.ToString(@"h\:mm\:ss") : t.ToString(@"m\:ss");

        /// <summary>Testo semplice: con i tempi ("0:12  frase") oppure solo le frasi, una per riga.</summary>
        public static string ToText(IEnumerable<TranscriptSegment> segments, bool withTimes)
        {
            var sb = new System.Text.StringBuilder();
            foreach (var s in segments)
            {
                if (withTimes) sb.Append('[').Append(FormatTime(s.Start)).Append("]  ");
                sb.AppendLine(s.Text);
            }
            return sb.ToString();
        }
    }
}

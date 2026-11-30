using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Media.MediaProperties;
using Windows.Media.Transcoding;
using Windows.Storage;

namespace ScreenLove.Video
{
    public enum AudioFormat { Mp3, M4a, Wav }

    /// <summary>Estrae la traccia audio di un video MP4 con le API multimediali di Windows.</summary>
    public static class AudioExtraction
    {
        public static string Extension(AudioFormat format) => format switch
        {
            AudioFormat.M4a => ".m4a",
            AudioFormat.Wav => ".wav",
            _ => ".mp3",
        };

        /// <summary>Il video ha una traccia audio? (registrazioni senza audio di sistema né microfono non ce l'hanno)</summary>
        public static async Task<bool> HasAudioAsync(string video)
        {
            var file = await StorageFile.GetFileFromPathAsync(video);
            var profile = await MediaEncodingProfile.CreateFromFileAsync(file);
            return profile.Audio != null;
        }

        /// <summary>Salva solo l'audio del video, nel formato scelto.</summary>
        public static Task ExtractAsync(string video, string output, AudioFormat format,
            Action<double>? progress = null, CancellationToken cancel = default)
        {
            var profile = format switch
            {
                AudioFormat.M4a => MediaEncodingProfile.CreateM4a(AudioEncodingQuality.High),
                AudioFormat.Wav => MediaEncodingProfile.CreateWav(AudioEncodingQuality.High),
                _ => MediaEncodingProfile.CreateMp3(AudioEncodingQuality.High),
            };
            return TranscodeAsync(video, output, profile, progress, cancel);
        }

        /// <summary>Audio nel formato che serve al riconoscimento del parlato: WAV PCM 16 kHz, mono, 16 bit.</summary>
        public static Task ExtractForSpeechAsync(string video, string output,
            Action<double>? progress = null, CancellationToken cancel = default)
        {
            var profile = MediaEncodingProfile.CreateWav(AudioEncodingQuality.Low);
            profile.Audio = AudioEncodingProperties.CreatePcm(16000, 1, 16);
            return TranscodeAsync(video, output, profile, progress, cancel);
        }

        private static async Task TranscodeAsync(string video, string output, MediaEncodingProfile profile,
            Action<double>? progress, CancellationToken cancel)
        {
            var source = await StorageFile.GetFileFromPathAsync(video);
            var sourceProfile = await MediaEncodingProfile.CreateFromFileAsync(source);
            if (sourceProfile.Audio == null)
                throw new InvalidOperationException("Il video non ha audio: è stato registrato senza audio di sistema né microfono.");

            profile.Video = null;
            var folder = await StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(Path.GetFullPath(output))!);
            var destination = await folder.CreateFileAsync(Path.GetFileName(output), CreationCollisionOption.ReplaceExisting);
            try
            {
                var transcoder = new MediaTranscoder { HardwareAccelerationEnabled = true };
                var prepared = await transcoder.PrepareFileTranscodeAsync(source, destination, profile);
                if (!prepared.CanTranscode)
                    throw new InvalidOperationException("Estrazione dell'audio non disponibile (" + prepared.FailureReason + ").");
                IAsyncActionWithProgress<double> op = prepared.TranscodeAsync();
                if (progress != null)
                    op.Progress = (_, p) => progress(p / 100.0);
                using (cancel.Register(() => op.Cancel()))
                    await op;
            }
            catch
            {
                try { File.Delete(output); } catch { /* ignorato */ }
                throw;
            }
        }

        /// <summary>
        /// Legge un WAV PCM 16 bit (mono o stereo) come campioni float tra -1 e 1, mono.
        /// I canali in più vengono mediati.
        /// </summary>
        public static float[] ReadPcm16(string wav, out int sampleRate)
        {
            using var reader = new BinaryReader(File.OpenRead(wav));
            if (new string(reader.ReadChars(4)) != "RIFF") throw new InvalidDataException("Il file non è un WAV.");
            reader.ReadInt32();
            if (new string(reader.ReadChars(4)) != "WAVE") throw new InvalidDataException("Il file non è un WAV.");

            int channels = 0, bits = 0;
            sampleRate = 0;
            while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
            {
                string id = new string(reader.ReadChars(4));
                long size = reader.ReadUInt32();
                long next = reader.BaseStream.Position + size + (size & 1);
                if (id == "fmt ")
                {
                    reader.ReadInt16(); // formato (PCM o WAVE_FORMAT_EXTENSIBLE)
                    channels = reader.ReadInt16();
                    sampleRate = reader.ReadInt32();
                    reader.ReadInt32();
                    reader.ReadInt16();
                    bits = reader.ReadInt16();
                }
                else if (id == "data")
                {
                    if (bits != 16 || channels < 1) throw new InvalidDataException($"WAV non supportato ({bits} bit, {channels} canali).");
                    // Alcuni scrittori lasciano la dimensione a 0 o al massimo: si legge fino alla fine.
                    long available = reader.BaseStream.Length - reader.BaseStream.Position;
                    if (size == 0 || size > available) size = available;
                    int frames = (int)(size / (2 * channels));
                    var samples = new float[frames];
                    var bytes = reader.ReadBytes(frames * 2 * channels);
                    for (int i = 0, b = 0; i < frames; i++)
                    {
                        int sum = 0;
                        for (int c = 0; c < channels; c++, b += 2)
                            sum += (short)(bytes[b] | (bytes[b + 1] << 8));
                        samples[i] = sum / (32768f * channels);
                    }
                    return samples;
                }
                if (next > reader.BaseStream.Length) break;
                reader.BaseStream.Position = next;
            }
            throw new InvalidDataException("Il WAV non contiene audio.");
        }
    }
}

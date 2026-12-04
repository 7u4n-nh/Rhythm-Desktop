using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using System.Diagnostics;
using System.IO;

namespace RhythmDesktop.Services;

/// <summary>
/// FFmpeg decodes files to PCM on a background task. NAudio consumes a buffered
/// PCM stream. Place ffmpeg.exe beside the application or add it to PATH.
/// </summary>
public sealed class AudioPlayer : IDisposable
{
    private WaveOutEvent? output;
    private BufferedWaveProvider? pcmBuffer;
    private EqualizerSampleProvider? equalizer;
    private Process? ffmpeg;
    private Task? decodeTask;
    private volatile bool decodeComplete;
    private readonly float[] gains = new float[10];
    private readonly object sync = new();

    public event Action? PlaybackStopped;

    public void Play(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new ArgumentException("La ruta del archivo está vacía.", nameof(path));
        if (!File.Exists(path))
            throw new FileNotFoundException("No se encontró el archivo de audio.", path);

        Stop();

        string ffmpegPath = FindFfmpeg();
        var startInfo = new ProcessStartInfo
        {
            FileName = ffmpegPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        startInfo.ArgumentList.Add("-hide_banner");
        startInfo.ArgumentList.Add("-loglevel");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-nostdin");
        startInfo.ArgumentList.Add("-i");
        startInfo.ArgumentList.Add(path);
        startInfo.ArgumentList.Add("-vn");
        startInfo.ArgumentList.Add("-f");
        startInfo.ArgumentList.Add("s16le");
        startInfo.ArgumentList.Add("-acodec");
        startInfo.ArgumentList.Add("pcm_s16le");
        startInfo.ArgumentList.Add("-ar");
        startInfo.ArgumentList.Add("48000");
        startInfo.ArgumentList.Add("-ac");
        startInfo.ArgumentList.Add("2");
        startInfo.ArgumentList.Add("pipe:1");

        ffmpeg = new Process { StartInfo = startInfo, EnableRaisingEvents = true };

        try
        {
            if (!ffmpeg.Start())
                throw new InvalidOperationException("No se pudo iniciar FFmpeg.");

            Task<string> stderrTask = ffmpeg.StandardError.ReadToEndAsync();
            var format = new WaveFormat(48000, 16, 2);
            var buffer = new BufferedWaveProvider(format)
            {
                BufferDuration = TimeSpan.FromSeconds(8),
                DiscardOnBufferOverflow = false,
                ReadFully = true
            };

            pcmBuffer = buffer;
            decodeComplete = false;
            var process = ffmpeg;

            decodeTask = Task.Run(async () =>
            {
                byte[] chunk = new byte[64 * 1024];
                Stream source = process.StandardOutput.BaseStream;

                try
                {
                    int bytesRead;
                    while ((bytesRead = await source.ReadAsync(chunk, 0, chunk.Length).ConfigureAwait(false)) > 0)
                    {
                        while (buffer.BufferedBytes + bytesRead > buffer.BufferLength && !process.HasExited)
                            await Task.Delay(10).ConfigureAwait(false);

                        if (process.HasExited)
                            break;

                        buffer.AddSamples(chunk, 0, bytesRead);
                    }
                }
                catch (ObjectDisposedException) { }
                catch (IOException) { }
                finally
                {
                    decodeComplete = true;
                    buffer.ReadFully = false;
                }
            });

            // Pre-buffer a short segment to avoid starting with an empty audio buffer.
            int targetBytes = (int)(format.AverageBytesPerSecond * 0.7);
            var timeout = Stopwatch.StartNew();

            while (buffer.BufferedBytes < targetBytes &&
                   !ffmpeg.HasExited &&
                   timeout.Elapsed < TimeSpan.FromSeconds(5))
            {
                Thread.Sleep(20);
            }

            if (buffer.BufferedBytes == 0 && ffmpeg.HasExited)
            {
                string error = stderrTask.GetAwaiter().GetResult();
                throw new InvalidOperationException(string.IsNullOrWhiteSpace(error)
                    ? "FFmpeg no pudo decodificar el archivo."
                    : $"FFmpeg: {error.Trim()}");
            }

            equalizer = new EqualizerSampleProvider(new Pcm16BitToSampleProvider(buffer));
            lock (sync)
                equalizer.SetGains((float[])gains.Clone());

            var playbackOutput = new WaveOutEvent
            {
                DesiredLatency = 120,
                NumberOfBuffers = 3
            };

            output = playbackOutput;
            playbackOutput.PlaybackStopped += (_, _) =>
            {
                // Stop() nulls output before stopping the device, so only natural EOF notifies the UI.
                if (ReferenceEquals(output, playbackOutput) &&
                    decodeComplete &&
                    buffer.BufferedBytes == 0)
                {
                    PlaybackStopped?.Invoke();
                }
            };

            playbackOutput.Init(equalizer);
            playbackOutput.Play();
        }
        catch
        {
            Stop();
            throw;
        }
    }

    private static string FindFfmpeg()
    {
        string besideApp = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
        return File.Exists(besideApp) ? besideApp : "ffmpeg.exe";
    }

    public void SetEqualizerGain(int band, float gainDb)
    {
        if (band < 0 || band >= gains.Length)
            return;

        lock (sync)
        {
            gains[band] = Math.Clamp(gainDb, -12f, 12f);
            equalizer?.SetGains((float[])gains.Clone());
        }
    }

    public void Pause() => output?.Pause();
    public void Resume() => output?.Play();

    public void Stop()
    {
        // Clear the active reference first so the device's Stop event cannot look like EOF.
        var oldOutput = output;
        output = null;
        decodeComplete = false;

        if (oldOutput is not null)
        {
            try { oldOutput.Stop(); }
            finally { oldOutput.Dispose(); }
        }

        pcmBuffer = null;
        equalizer = null;

        var oldProcess = ffmpeg;
        ffmpeg = null;

        if (oldProcess is not null)
        {
            try
            {
                if (!oldProcess.HasExited)
                    oldProcess.Kill(entireProcessTree: true);

                oldProcess.WaitForExit(1500);
            }
            catch
            {
                // The process may already have exited or been disposed.
            }
            finally
            {
                oldProcess.Dispose();
            }
        }

        decodeTask = null;
    }

    public void Dispose() => Stop();
}

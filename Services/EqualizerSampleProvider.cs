using NAudio.Dsp;
using NAudio.Wave;
using System.Threading;

namespace RhythmDesktop.Services;

// Ecualizador paramétrico de 10 bandas. Ganancia en dB; 0 dB = respuesta plana.
public sealed class EqualizerSampleProvider : ISampleProvider
{
    private static readonly float[] Frequencies =
        { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };

    private readonly ISampleProvider source;
    private readonly int channels;
    private readonly int sampleRate;

    // The audio thread reads one complete filter bank while the UI builds and swaps another.
    private BiQuadFilter[][] filters;

    public EqualizerSampleProvider(ISampleProvider source)
    {
        this.source = source ?? throw new ArgumentNullException(nameof(source));
        channels = source.WaveFormat.Channels;
        sampleRate = source.WaveFormat.SampleRate;

        if (channels <= 0 || sampleRate <= 0)
            throw new ArgumentException("Formato de audio no válido.", nameof(source));

        filters = CreateFilterBank(new float[10]);
    }

    public WaveFormat WaveFormat => source.WaveFormat;

    public void SetGains(IReadOnlyList<float> gains)
    {
        if (gains is null || gains.Count < Frequencies.Length)
            throw new ArgumentException("Se requieren 10 valores de ganancia.", nameof(gains));

        var newFilters = CreateFilterBank(gains);
        Interlocked.Exchange(ref filters, newFilters);
    }

    private BiQuadFilter[][] CreateFilterBank(IReadOnlyList<float> gains)
    {
        var bank = new BiQuadFilter[Frequencies.Length][];

        for (int band = 0; band < Frequencies.Length; band++)
        {
            bank[band] = new BiQuadFilter[channels];
            float frequency = Math.Min(Frequencies[band], sampleRate * 0.45f);
            float gain = Math.Clamp(gains[band], -24f, 24f);

            for (int channel = 0; channel < channels; channel++)
                bank[band][channel] = BiQuadFilter.PeakingEQ(sampleRate, frequency, 1.0f, gain);
        }

        return bank;
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = source.Read(buffer, offset, count);
        var activeFilters = Volatile.Read(ref filters);

        for (int n = 0; n < read; n++)
        {
            int channel = n % channels;
            float sample = buffer[offset + n];

            for (int band = 0; band < activeFilters.Length; band++)
                sample = activeFilters[band][channel].Transform(sample);

            buffer[offset + n] = sample;
        }

        return read;
    }
}

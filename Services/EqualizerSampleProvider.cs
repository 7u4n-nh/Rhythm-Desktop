using NAudio.Dsp;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace RhythmDesktop.Services;

// 10-band peaking EQ. Values are gain in dB; zero means flat response.
public sealed class EqualizerSampleProvider : ISampleProvider
{
    private static readonly float[] Frequencies = { 31, 62, 125, 250, 500, 1000, 2000, 4000, 8000, 16000 };
    private readonly ISampleProvider source;
    private readonly BiQuadFilter[][] filters;
    private readonly int channels;
    private readonly int sampleRate;

    public EqualizerSampleProvider(ISampleProvider source)
    {
        this.source = source;
        channels = source.WaveFormat.Channels;
        sampleRate = source.WaveFormat.SampleRate;
        filters = new BiQuadFilter[10][];
        for (int band = 0; band < 10; band++)
            filters[band] = new BiQuadFilter[channels];
        SetGains(new float[10]);
    }

    public WaveFormat WaveFormat => source.WaveFormat;

    public void SetGains(IReadOnlyList<float> gains)
    {
        for (int band = 0; band < 10; band++)
        {
            float frequency = Math.Min(Frequencies[band], sampleRate * 0.45f);
            for (int ch = 0; ch < channels; ch++)
                filters[band][ch] = BiQuadFilter.PeakingEQ(sampleRate, frequency, 1.0f, gains[band]);
        }
    }

    public int Read(float[] buffer, int offset, int count)
    {
        int read = source.Read(buffer, offset, count);
        for (int n = 0; n < read; n++)
        {
            int channel = n % channels;
            float sample = buffer[offset + n];
            for (int band = 0; band < 10; band++)
                sample = filters[band][channel].Transform(sample);
            buffer[offset + n] = sample;
        }
        return read;
    }
}

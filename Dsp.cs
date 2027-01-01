namespace MicBoost;

/// Mono FIFO between two devices with independent clocks. Reads are resampled by
/// up to 0.5% so the fill level stays at the target instead of drifting into gaps.
public sealed class DriftBuffer(int target)
{
    const int Size = 1 << 14, Mask = Size - 1;
    const double MaxCorrection = 0.005;

    readonly float[] ring = new float[Size];
    long written;
    double position;
    double smoothedFill = target;
    bool primed;

    public int Underruns { get; private set; }
    public double Fill => written - position;

    public void Write(ReadOnlySpan<float> samples)
    {
        foreach (var s in samples) ring[written++ & Mask] = s;
        if (Fill > target * 4) Prime();
    }

    public void Read(Span<float> output)
    {
        if (!primed)
        {
            if (Fill < target) { output.Clear(); return; }
            Prime();
        }

        smoothedFill += (Fill - smoothedFill) * 0.02;
        double step = 1 + Math.Clamp((smoothedFill - target) * 1e-5, -MaxCorrection, MaxCorrection);

        for (int i = 0; i < output.Length; i++)
        {
            long n = (long)position;
            if (n + 2 >= written)
            {
                output[i..].Clear();
                primed = false;
                Underruns++;
                return;
            }
            float t = (float)(position - n);
            float a = n > 0 ? ring[(n - 1) & Mask] : 0, b = ring[n & Mask], c = ring[(n + 1) & Mask], d = ring[(n + 2) & Mask];
            output[i] = b + 0.5f * t * (c - a + t * (2 * a - 5 * b + 4 * c - d + t * (3 * (b - c) + d - a)));
            position += step;
        }
    }

    void Prime()
    {
        position = written - target;
        smoothedFill = target;
        primed = true;
    }
}

/// 80 Hz high-pass, smoothed gain, then a 2 ms look-ahead limiter.
public sealed class VoiceChain
{
    public const float Ceiling = 0.891f; // -1 dBFS
    const int Window = 96;

    readonly float[] delay = new float[Window], needed = new float[Window], held = new float[Window];
    readonly float b0, b1, a1, a2, release, gainSmoothing;
    float x1, x2, y1, y2, gain, envelope = 1;
    int index;

    public VoiceChain(int sampleRate, float initialGain)
    {
        gain = initialGain;
        double w = 2 * Math.PI * 80 / sampleRate, cos = Math.Cos(w), alpha = Math.Sin(w) / Math.Sqrt(2), a0 = 1 + alpha;
        b0 = (float)((1 + cos) / 2 / a0);
        b1 = -2 * b0;
        a1 = (float)(-2 * cos / a0);
        a2 = (float)((1 - alpha) / a0);
        release = 1 - MathF.Exp(-1f / (0.08f * sampleRate));
        gainSmoothing = 1 - MathF.Exp(-1f / (0.01f * sampleRate));
        Array.Fill(needed, 1f);
        Array.Fill(held, 1f);
    }

    public void Process(Span<float> samples, float targetGain)
    {
        foreach (ref float s in samples)
        {
            float y = b0 * (s + x2) + b1 * x1 - a1 * y1 - a2 * y2;
            x2 = x1; x1 = s; y2 = y1; y1 = y;

            gain += (targetGain - gain) * gainSmoothing;
            y *= gain;

            // Every averaged value already covers the delayed sample's own requirement,
            // so the output cannot exceed the ceiling.
            float magnitude = MathF.Abs(y);
            delay[index] = y;
            needed[index] = magnitude > Ceiling ? Ceiling / magnitude : 1;
            float minimum = 1;
            foreach (float n in needed) minimum = MathF.Min(minimum, n);
            envelope = minimum < envelope ? minimum : envelope + (minimum - envelope) * release;
            held[index] = envelope;
            float sum = 0;
            foreach (float h in held) sum += h;

            index = (index + 1) % Window;
            s = Math.Clamp(delay[index] * (sum / Window), -Ceiling, Ceiling);
        }
    }
}

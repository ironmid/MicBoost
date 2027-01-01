using System.Runtime.InteropServices;

namespace MicBoost;

public enum NoiseMode { Off, Standard, Strong }

/// RNNoise speech denoiser. Standard keeps a little of the original so the voice stays natural;
/// Strong also closes a gate whenever the network hears no speech.
public sealed class Denoiser(NoiseMode mode) : IDisposable
{
    public const int FrameSize = 480;
    const float StandardDry = 0.1f;
    const float SpeechThreshold = 0.6f;
    const int HoldFrames = 30;
    const float CloseStep = 1f / (10 * FrameSize), OpenStep = 1f / FrameSize;

    readonly nint state = denoise_new();
    readonly float[] dry = new float[FrameSize], previous = new float[FrameSize];
    float gate = 1;
    int hold = HoldFrames;

    public unsafe void Process(Span<float> frame)
    {
        // The network's output lags its input by one frame, so mix with the previous one.
        previous.AsSpan().CopyTo(dry);
        frame.CopyTo(previous);

        float speech;
        fixed (float* samples = frame) speech = denoise_process(state, samples);

        if (mode == NoiseMode.Standard)
        {
            for (int i = 0; i < FrameSize; i++) frame[i] += (dry[i] - frame[i]) * StandardDry;
            return;
        }

        hold = speech >= SpeechThreshold ? HoldFrames : Math.Max(0, hold - 1);
        float step = hold > 0 ? OpenStep : -CloseStep;
        foreach (ref float s in frame)
        {
            gate = Math.Clamp(gate + step, 0, 1);
            s *= gate;
        }
    }

    public void Dispose() => denoise_free(state);

    [DllImport("micboost_denoise")]
    static extern nint denoise_new();

    [DllImport("micboost_denoise")]
    static extern unsafe float denoise_process(nint state, float* samples);

    [DllImport("micboost_denoise")]
    static extern void denoise_free(nint state);
}

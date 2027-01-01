using System.Runtime.InteropServices;

namespace MicBoost;

public sealed class Engine : IDisposable
{
    const int SampleRate = 48000;
    const int TargetFill = SampleRate / 50;
    const long BufferDuration = 200_000; // 20 ms in 100 ns units
    const uint EventCallback = 0x00040000, AutoConvert = 0x80000000, GoodResampler = 0x08000000;
    const uint SilentPacket = 2;

    readonly string inputId, outputId;
    readonly NoiseMode noiseMode;
    readonly float[] frame = new float[Denoiser.FrameSize];
    int framed;
    readonly ManualResetEvent stop = new(false);
    readonly Thread thread;
    volatile float gain;
    float inputPeak, outputPeak;

    public Engine(string inputId, string outputId, float gainDb, NoiseMode noiseMode)
    {
        this.noiseMode = noiseMode;
        this.inputId = inputId;
        this.outputId = outputId;
        GainDb = gainDb;
        thread = new Thread(Run) { IsBackground = true, Name = "MicBoost audio" };
        thread.SetApartmentState(ApartmentState.MTA);
        thread.Start();
    }

    public float GainDb { set => gain = MathF.Pow(10, value / 20); }
    public Exception? Error { get; private set; }
    public bool RawCapture { get; private set; }
    public int Underruns { get; private set; }
    public bool Faulted => !thread.IsAlive;

    public float TakeInputPeak() => Interlocked.Exchange(ref inputPeak, 0);
    public float TakeOutputPeak() => Interlocked.Exchange(ref outputPeak, 0);

    public void Dispose()
    {
        stop.Set();
        thread.Join();
        stop.Dispose();
    }

    void Run()
    {
        IAudioClient2? input = null, output = null;
        try
        {
            uint task = 0;
            AvSetMmThreadCharacteristics("Pro Audio", ref task);
            using var inputReady = new AutoResetEvent(false);
            using var outputReady = new AutoResetEvent(false);
            using var denoiser = noiseMode == NoiseMode.Off ? null : new Denoiser(noiseMode);

            input = Devices.OpenClient(inputId);
            RawCapture = TrySetRaw(input);
            Initialize(input, 1, inputReady);
            output = Devices.OpenClient(outputId);
            Initialize(output, 2, outputReady);

            var capture = Service<IAudioCaptureClient>(input);
            var render = Service<IAudioRenderClient>(output);
            Devices.Check(output.GetBufferSize(out uint outputFrames));

            var fifo = new DriftBuffer(TargetFill);
            var chain = new VoiceChain(SampleRate, gain);
            var mono = new float[outputFrames];

            Devices.Check(render.GetBuffer(outputFrames, out _));
            Devices.Check(render.ReleaseBuffer(outputFrames, SilentPacket));
            Devices.Check(input.Start());
            Devices.Check(output.Start());

            WaitHandle[] handles = [stop, inputReady, outputReady];
            while (true)
            {
                int signal = WaitHandle.WaitAny(handles, 2000);
                if (signal == 0) return;
                if (signal == WaitHandle.WaitTimeout) throw new TimeoutException("Ses aygıtı yanıt vermiyor.");
                Capture(capture, fifo, denoiser);
                Devices.Check(output.GetCurrentPadding(out uint padding));
                if (outputFrames > padding) Render(render, fifo, chain, mono.AsSpan(0, (int)(outputFrames - padding)));
                Underruns = fifo.Underruns;
            }
        }
        catch (Exception e)
        {
            Error = e;
        }
        finally
        {
            input?.Stop();
            output?.Stop();
            if (input != null) Marshal.FinalReleaseComObject(input);
            if (output != null) Marshal.FinalReleaseComObject(output);
        }
    }

    unsafe void Capture(IAudioCaptureClient capture, DriftBuffer fifo, Denoiser? denoiser)
    {
        while (true)
        {
            Devices.Check(capture.GetNextPacketSize(out uint pending));
            if (pending == 0) return;
            Devices.Check(capture.GetBuffer(out nint data, out uint frames, out uint flags, out _, out _));
            var samples = new Span<float>((void*)data, (int)frames);
            if ((flags & SilentPacket) != 0) samples.Clear();
            RaisePeak(ref inputPeak, samples);
            if (denoiser == null) fifo.Write(samples);
            else Denoise(samples, fifo, denoiser);
            Devices.Check(capture.ReleaseBuffer(frames));
        }
    }

    void Denoise(ReadOnlySpan<float> samples, DriftBuffer fifo, Denoiser denoiser)
    {
        while (samples.Length > 0)
        {
            int count = Math.Min(samples.Length, frame.Length - framed);
            samples[..count].CopyTo(frame.AsSpan(framed));
            samples = samples[count..];
            framed += count;
            if (framed < frame.Length) return;
            denoiser.Process(frame);
            fifo.Write(frame);
            framed = 0;
        }
    }

    unsafe void Render(IAudioRenderClient render, DriftBuffer fifo, VoiceChain chain, Span<float> mono)
    {
        fifo.Read(mono);
        chain.Process(mono, gain);
        RaisePeak(ref outputPeak, mono);
        Devices.Check(render.GetBuffer((uint)mono.Length, out nint data));
        var stereo = new Span<float>((void*)data, mono.Length * 2);
        for (int i = 0; i < mono.Length; i++) stereo[2 * i] = stereo[2 * i + 1] = mono[i];
        Devices.Check(render.ReleaseBuffer((uint)mono.Length, 0));
    }

    static void RaisePeak(ref float peak, ReadOnlySpan<float> samples)
    {
        float max = 0;
        foreach (float s in samples) max = MathF.Max(max, MathF.Abs(s));
        if (max > Volatile.Read(ref peak)) Volatile.Write(ref peak, max);
    }

    // Raw mode bypasses the vendor and Windows voice effects; not every driver offers it.
    static bool TrySetRaw(IAudioClient2 client)
    {
        var properties = new AudioClientProperties { Size = (uint)Marshal.SizeOf<AudioClientProperties>(), Options = 1 };
        return client.SetClientProperties(ref properties) >= 0;
    }

    static void Initialize(IAudioClient2 client, ushort channels, AutoResetEvent ready)
    {
        var format = WaveFormat.Float(channels, SampleRate);
        Devices.Check(client.Initialize(0, EventCallback | AutoConvert | GoodResampler, BufferDuration, 0, ref format, 0));
        Devices.Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
    }

    static T Service<T>(IAudioClient2 client)
    {
        var iid = typeof(T).GUID;
        Devices.Check(client.GetService(ref iid, out var service));
        return (T)service;
    }

    [DllImport("avrt.dll", CharSet = CharSet.Unicode, EntryPoint = "AvSetMmThreadCharacteristicsW")]
    static extern nint AvSetMmThreadCharacteristics(string task, ref uint index);
}

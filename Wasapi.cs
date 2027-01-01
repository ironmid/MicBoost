using System.Runtime.InteropServices;

namespace MicBoost;

public enum DataFlow { Render = 0, Capture = 1 }

public sealed record AudioDevice(string Id, string Name)
{
    public override string ToString() => Name;
}

public static class Devices
{
    static readonly PropertyKey FriendlyName = new() { Fmtid = new("a45c254e-df1c-4efd-8020-67d146a850e0"), Pid = 14 };

    public static List<AudioDevice> List(DataFlow flow)
    {
        const int Active = 1;
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Check(enumerator.EnumAudioEndpoints(flow, Active, out var collection));
        Check(collection.GetCount(out var count));
        var result = new List<AudioDevice>((int)count);
        for (uint i = 0; i < count; i++)
        {
            Check(collection.Item(i, out var device));
            Check(device.GetId(out var id));
            Check(device.OpenPropertyStore(0, out var store));
            var key = FriendlyName;
            Check(store.GetValue(ref key, out var value));
            result.Add(new(id, Marshal.PtrToStringUni(value.Pointer) ?? id));
            PropVariantClear(ref value);
        }
        return result;
    }

    internal static IAudioClient2 OpenClient(string id)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        Check(enumerator.GetDevice(id, out var device));
        var iid = typeof(IAudioClient2).GUID;
        Check(device.Activate(ref iid, 23, 0, out var client));
        return (IAudioClient2)client;
    }

    internal static void Check(int hr) => Marshal.ThrowExceptionForHR(hr);

    [DllImport("ole32.dll")]
    static extern int PropVariantClear(ref PropVariant value);
}

[StructLayout(LayoutKind.Sequential)]
struct PropertyKey { public Guid Fmtid; public uint Pid; }

[StructLayout(LayoutKind.Explicit, Size = 24)]
struct PropVariant
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public nint Pointer;
}

[StructLayout(LayoutKind.Sequential)]
struct AudioClientProperties { public uint Size; public int Offload; public int Category; public int Options; }

[StructLayout(LayoutKind.Sequential, Pack = 2)]
struct WaveFormat
{
    public ushort Tag, Channels;
    public uint SampleRate, BytesPerSecond;
    public ushort BlockAlign, BitsPerSample, ExtraSize;

    public static WaveFormat Float(ushort channels, uint rate) => new()
    {
        Tag = 3,
        Channels = channels,
        SampleRate = rate,
        BytesPerSecond = rate * channels * 4,
        BlockAlign = (ushort)(channels * 4),
        BitsPerSample = 32,
    };
}

[ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
class MMDeviceEnumerator { }

[ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceEnumerator
{
    [PreserveSig] int EnumAudioEndpoints(DataFlow flow, int stateMask, out IMMDeviceCollection devices);
    [PreserveSig] int GetDefaultAudioEndpoint(DataFlow flow, int role, out IMMDevice device);
    [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IMMDevice device);
}

[ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDeviceCollection
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int Item(uint index, out IMMDevice device);
}

[ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IMMDevice
{
    [PreserveSig] int Activate(ref Guid iid, int context, nint parameters, [MarshalAs(UnmanagedType.IUnknown)] out object result);
    [PreserveSig] int OpenPropertyStore(int access, out IPropertyStore store);
    [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
}

[ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IPropertyStore
{
    [PreserveSig] int GetCount(out uint count);
    [PreserveSig] int GetAt(uint index, out PropertyKey key);
    [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
}

[ComImport, Guid("726778CD-F60A-4EDA-82DE-E47610CD78AA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioClient2
{
    [PreserveSig] int Initialize(int shareMode, uint flags, long bufferDuration, long period, ref WaveFormat format, nint session);
    [PreserveSig] int GetBufferSize(out uint frames);
    [PreserveSig] int GetStreamLatency(out long latency);
    [PreserveSig] int GetCurrentPadding(out uint frames);
    [PreserveSig] int IsFormatSupported(int shareMode, ref WaveFormat format, out nint closest);
    [PreserveSig] int GetMixFormat(out nint format);
    [PreserveSig] int GetDevicePeriod(out long normal, out long minimum);
    [PreserveSig] int Start();
    [PreserveSig] int Stop();
    [PreserveSig] int Reset();
    [PreserveSig] int SetEventHandle(nint handle);
    [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    [PreserveSig] int IsOffloadCapable(int category, out int capable);
    [PreserveSig] int SetClientProperties(ref AudioClientProperties properties);
}

[ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioCaptureClient
{
    [PreserveSig] int GetBuffer(out nint data, out uint frames, out uint flags, out long devicePosition, out long qpcPosition);
    [PreserveSig] int ReleaseBuffer(uint frames);
    [PreserveSig] int GetNextPacketSize(out uint frames);
}

[ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IAudioRenderClient
{
    [PreserveSig] int GetBuffer(uint frames, out nint data);
    [PreserveSig] int ReleaseBuffer(uint frames, uint flags);
}

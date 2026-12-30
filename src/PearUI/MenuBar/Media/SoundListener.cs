using System.Runtime.InteropServices;
using PearUI.Core;

namespace PearUI.MenuBar;

/// <summary>
/// Hears what the PC is playing (never the microphone) and turns it into the heights of the player's bars. Only while the player is open
/// and something plays. The sound is measured in memory and dropped at once.
/// </summary>
internal sealed class SoundListener : IDisposable
{
    public const int Bars = 40;
    private const int Window = 2048;

    private readonly object _gate = new();
    private readonly float[] _bars = new float[Bars];
    private readonly ManualResetEvent _stop = new(false);
    private long _heard;

    public SoundListener() => new Thread(Run) { IsBackground = true, Name = "Sound bars" }.Start();

    /// <summary>The newest heights, 0 to 1. All zero while nothing sounds.</summary>
    public void Read(float[] into)
    {
        lock (_gate)
        {
            if (Environment.TickCount64 - _heard > 150) Array.Clear(into);   // Windows gives nothing at all during silence
            else _bars.CopyTo(into, 0);
        }
    }

    public void Dispose() => _stop.Set();

    private void Run()
    {
        try
        {
            // The sound can move to another device meanwhile: then the old one ends with an error, and it starts again on the new one.
            for (int tries = 0; tries < 5; tries++)
            {
                try { Listen(); return; }
                catch (COMException) { if (_stop.WaitOne(600)) return; }
            }
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
    }

    private void Listen()
    {
        IAudioClient client = null;
        IntPtr format = IntPtr.Zero;
        try
        {
            var devices = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")));
            Check(devices.GetDefaultAudioEndpoint(0, 1, out var device));
            var iid = typeof(IAudioClient).GUID;
            Check(device.Activate(ref iid, 23, IntPtr.Zero, out object o));
            client = (IAudioClient)o;
            Check(client.GetMixFormat(out format));
            int channels = Marshal.ReadInt16(format, 2), rate = Marshal.ReadInt32(format, 4), bits = Marshal.ReadInt16(format, 14), tag = (ushort)Marshal.ReadInt16(format, 0);
            bool real = tag == 3 || tag == 0xFFFE && Marshal.PtrToStructure<Guid>(format + 24) == new Guid("00000003-0000-0010-8000-00AA00389B71");
            if (!real || bits != 32 || channels < 1) return;   // Windows mixes in floating point; anything else is not worth guessing at

            Check(client.Initialize(0 /*shared*/, 0x00020000 /*what is played, not recorded*/, 2_000_000, 0, format, IntPtr.Zero));
            var capture = typeof(IAudioCaptureClient).GUID;
            Check(client.GetService(ref capture, out object s));
            var sound = (IAudioCaptureClient)s;
            Check(client.Start());

            var ring = new float[Window];
            var window = new float[Window];
            var bars = new float[Bars];
            float[] frame = Array.Empty<float>();
            int at = 0;
            while (!_stop.WaitOne(15))
            {
                bool any = false;
                Check(sound.GetNextPacketSize(out uint waiting));
                while (waiting > 0)
                {
                    Check(sound.GetBuffer(out IntPtr data, out uint frames, out uint flags, out _, out _));
                    int count = (int)frames * channels;
                    if (frame.Length < count) frame = new float[count];
                    bool silent = (flags & 2) != 0;
                    if (!silent) Marshal.Copy(data, frame, 0, count);
                    for (int f = 0; f < frames; f++)
                    {
                        float sum = 0;
                        if (!silent) for (int c = 0; c < channels; c++) sum += frame[f * channels + c];
                        ring[at] = sum / channels;
                        at = (at + 1) % Window;
                    }
                    Check(sound.ReleaseBuffer(frames));
                    any |= !silent;
                    Check(sound.GetNextPacketSize(out waiting));
                }
                if (!any) continue;
                for (int i = 0; i < Window; i++) window[i] = ring[(at + i) % Window];
                SoundMath.Bands(window, rate, bars);
                lock (_gate) { bars.CopyTo(_bars, 0); _heard = Environment.TickCount64; }
            }
            client.Stop();
        }
        finally
        {
            if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format);
            if (client != null) Marshal.ReleaseComObject(client);
        }
    }

    private static void Check(int result) { if (result < 0) throw new COMException("The sound could not be read.", result); }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        [PreserveSig] int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        [PreserveSig] int Activate(ref Guid iid, int context, IntPtr parameters, [MarshalAs(UnmanagedType.IUnknown)] out object made);
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, IntPtr format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        [PreserveSig] int IsFormatSupported(int mode, IntPtr format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr format);
        [PreserveSig] int GetDevicePeriod(out long normal, out long least);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong time);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }
}

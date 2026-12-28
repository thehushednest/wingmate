using System.Runtime.InteropServices;
using Wingmate.Core;

namespace Wingmate;

/// <summary>Records from the default microphone until the speaker pauses.</summary>
static class Mic
{
    [StructLayout(LayoutKind.Sequential, Pack = 1)] struct FORMAT { public ushort tag, channels; public uint rate, bytes; public ushort align, bits, extra; }
    [StructLayout(LayoutKind.Sequential)] struct HEADER { public IntPtr data; public int length, recorded; public IntPtr user; public uint flags, loops; public IntPtr next, reserved; }
    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr h, uint device, ref FORMAT f, IntPtr callback, IntPtr instance, uint flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr h, IntPtr header, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr h);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr h);
    [DllImport("winmm.dll")] public static extern uint waveInGetNumDevs();

    /// <summary>What was said, or nothing when nobody spoke. `enough` ends the recording early but keeps it; `stop` throws it away.</summary>
    public static short[] Record(Action<double> level, Func<bool> enough, CancellationToken stop)
    {
        const int count = 6, bytes = Ears.Frame * 2;
        var f = new FORMAT { tag = 1, channels = 1, rate = Ears.Rate, bytes = Ears.Rate * 2, align = 2, bits = 16 };
        using var ready = new AutoResetEvent(false);
        var error = waveInOpen(out var h, uint.MaxValue, ref f, ready.SafeWaitHandle.DangerousGetHandle(), IntPtr.Zero, 0x50000);
        if (error != 0) throw new WingError(error is 2 or 6 ? "no microphone found" : $"the microphone cannot be used (error {error}); check Settings > Privacy > Microphone");
        var size = Marshal.SizeOf<HEADER>();
        var headers = new IntPtr[count];
        var ears = new Ears();
        try
        {
            for (var i = 0; i < count; i++)
            {
                headers[i] = Marshal.AllocHGlobal(size + bytes);
                Marshal.StructureToPtr(new HEADER { data = headers[i] + size, length = bytes }, headers[i], false);
                if (waveInPrepareHeader(h, headers[i], size) != 0 || waveInAddBuffer(h, headers[i], size) != 0) throw new WingError("the microphone gave an error");
            }
            if (waveInStart(h) != 0) throw new WingError("the microphone gave an error");
            for (var i = 0; ;)
            {
                stop.ThrowIfCancellationRequested();
                if (enough()) return ears.Speech;
                var b = Marshal.PtrToStructure<HEADER>(headers[i]);
                if ((b.flags & 1) == 0) // not done yet
                {
                    if (!ready.WaitOne(2000) && (Marshal.PtrToStructure<HEADER>(headers[i]).flags & 1) == 0) throw new WingError("the microphone sends no sound");
                    continue;
                }
                var frame = new short[b.recorded / 2];
                Marshal.Copy(b.data, frame, 0, frame.Length);
                level(Ears.Level(Ears.Volume(frame)));
                if (frame.Length > 0 && ears.Feed(frame) is Ears.State.Done or Ears.State.Silent) return ears.Speech;
                if (waveInAddBuffer(h, headers[i], size) != 0) throw new WingError("the microphone gave an error");
                i = (i + 1) % count;
            }
        }
        finally
        {
            waveInReset(h);
            foreach (var p in headers) if (p != IntPtr.Zero) { waveInUnprepareHeader(h, p, size); }
            waveInClose(h);
            foreach (var p in headers) if (p != IntPtr.Zero) Marshal.FreeHGlobal(p);
        }
    }
}

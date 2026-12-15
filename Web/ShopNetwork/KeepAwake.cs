using System.Runtime.InteropServices;

namespace Web.ShopNetwork;

/// <summary>
/// While other PCs may connect, Windows must not put the main PC to sleep when nobody touches it: every other PC would stop. The screen
/// may still turn off. (It cannot stop someone choosing Sleep, or closing a laptop's lid.)
/// </summary>
public sealed class KeepAwake : IDisposable
{
    private const uint Continuous = 0x80000000, SystemRequired = 0x00000001;

    private readonly object _gate = new();
    private Thread? _thread;
    private ManualResetEventSlim? _stop;

    public void Set(bool on)
    {
        if (!OperatingSystem.IsWindows()) return;
        lock (_gate)
        {
            if (on == (_thread is not null)) return;
            if (on)
            {
                // The request belongs to the thread that made it and ends with it, so it gets one of its own.
                var stop = _stop = new ManualResetEventSlim();
                _thread = new Thread(() =>
                {
                    SetThreadExecutionState(Continuous | SystemRequired);
                    stop.Wait();
                    SetThreadExecutionState(Continuous);
                }) { IsBackground = true, Name = "Keep awake" };
                _thread.Start();
            }
            else
            {
                _stop!.Set();
                _thread = null;
            }
        }
    }

    public void Dispose() => Set(false);

    [DllImport("kernel32.dll")]
    private static extern uint SetThreadExecutionState(uint flags);
}

using System.Runtime.InteropServices;
using Microsoft.Win32;
using PearUI.Core;
using PearUI.Shell;

namespace PearUI.Tools;

/// <summary>
/// Keeps the PC from going to sleep by itself, for a while or until it is switched off. Windows ties the request to the thread that made it, so one thread
/// makes it and stays; it sleeps until the time is up or something changes.
/// </summary>
internal static class KeepAwake
{
    private const uint Continuous = 0x80000000, System_ = 1, Display = 2;
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint flags);

    private static readonly object Gate = new();
    private static readonly AutoResetEvent Signal = new(false);
    private static AwakePlan _plan;
    private static Thread _thread;

    /// <summary>On any thread.</summary>
    public static event Action Changed;

    public static AwakePlan Plan { get { lock (Gate) return _plan; } }

    /// <summary>On until switched off; when it is on already: off.</summary>
    public static ActionResult Toggle() => Set(Plan.Toggled(Environment.TickCount64));

    /// <summary>For so long from now, also when it was on already.</summary>
    public static ActionResult For(int minutes) => Set(AwakePlan.For(minutes, Environment.TickCount64));

    public static ActionResult Stop() => Set(default);

    private static ActionResult Set(AwakePlan plan)
    {
        lock (Gate)
        {
            _plan = plan;
            if (_thread == null)
            {
                if (!plan.On) return ActionResult.Done(Describe(plan));
                _thread = new Thread(Work) { IsBackground = true, Name = "PearUI keep awake" };
                _thread.Start();
                SystemEvents.PowerModeChanged += (_, _) => Signal.Set();   // waiting does not count the time the PC slept
            }
        }
        Signal.Set();
        Changed?.Invoke();
        return ActionResult.Done(Describe(plan));
    }

    /// <summary>A setting changed: whether the screen stays on too.</summary>
    public static void Refresh() { if (Plan.On) Signal.Set(); }

    public static string Describe(AwakePlan plan) =>
        !plan.On ? Loc.T("The PC may sleep again")
        : plan.Until is { } end ? Loc.F("The PC stays awake until {0}", DateTime.Now.AddMilliseconds(end - Environment.TickCount64).ToString("t"))
        : Loc.T("The PC stays awake until you switch this off");

    private static void Work()
    {
        while (true)
        {
            AwakePlan plan;
            bool over;
            lock (Gate)
            {
                over = _plan.Over(Environment.TickCount64);
                if (over) _plan = default;
                plan = _plan;
            }
            SetThreadExecutionState(!plan.On ? Continuous : Continuous | System_ | (SettingsStore.Current.ToolKeepAwakeScreen ? Display : 0));
            if (over)
            {
                Changed?.Invoke();
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => { if (!FullScreenGuard.IsFullScreenAppActive()) ShortcutToast.Show(null, Describe(default)); });
            }
            Signal.WaitOne(plan.Wait(Environment.TickCount64));
        }
    }
}

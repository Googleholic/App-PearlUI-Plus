using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;
using PearUI.Core;
using PearUI.ControlCenter;
using PearUI.Launcher;
using PearUI.MenuBar;
using PearUI.Shell;
using PearUI.Workspaces;

namespace PearUI.Actions;

/// <summary>
/// Work, then a break (Settings: Focus…), as a live activity. When a part ends is saved, so it goes on after PearUI starts again. It counts whole
/// minutes: one timer, once a minute, and none at all while it is not running. <see cref="FocusRun"/> knows the rest. UI thread.
/// </summary>
internal static class FocusTimer
{
    private const string Glyph = "\uE916";

    private static AppSettings S => SettingsStore.Current;
    private static readonly DispatcherTimer Wait = new(DispatcherPriority.Background);
    private static FocusRun _run;
    private static Activity _activity;
    private static bool _started, _listening;

    public static bool Running => _run.Running;

    /// <summary>With PearUI: goes on with the timer that ran when it ended.</summary>
    public static void Start()
    {
        if (_started) return;
        _started = true;
        Wait.Tick += (_, _) => Look();
        if (Application.Current != null) Application.Current.Exit += (_, _) => Leave();
        var now = DateTime.UtcNow;
        _run = FocusRun.Restore(S.FocusTimerPhase, S.FocusTimerEnd, now).At(now, S.FocusTimerWork, S.FocusTimerBreak, S.FocusRepeat);
        if (_run.Running) Enter(); else if (S.FocusTimerPhase.Length > 0 || S.FocusTimerTurnedOn) Stop();
    }

    /// <param name="work">Minutes; null: as in Settings.</param>
    public static void Begin(int? work = null, int? pause = null)
    {
        S.FocusTimerWork = FocusRun.Minutes(work ?? S.FocusWorkMinutes);
        S.FocusTimerBreak = FocusRun.Minutes(pause ?? S.FocusBreakMinutes);
        _run = FocusRun.Work(DateTime.UtcNow, S.FocusTimerWork);
        Enter();
        if (!Outcome.ActivitiesShow) ShortcutToast.Show(null, Loc.F("Focus for {0} min", S.FocusTimerWork));   // nothing else would say that it runs
    }

    public static void Stop()
    {
        _run = default;
        Enter();
    }

    /// <summary>To the break now, or from the break to the next round.</summary>
    public static void Skip()
    {
        if (!_run.Running) return;
        _run = _run.Following(DateTime.UtcNow, S.FocusTimerWork, S.FocusTimerBreak, again: true);
        Enter();
    }

    /// <summary>A part begins, or it is over: saves that, and sets Do Not Disturb and the activity to match.</summary>
    private static void Enter()
    {
        (S.FocusTimerPhase, S.FocusTimerEnd) = _run.Running ? (_run.Phase.ToString(), (DateTime?)_run.EndUtc) : ("", null);
        Quiet(_run.Phase == FocusPhase.Work && S.FocusQuiet);
        SettingsStore.Save(raiseEvent: false);
        Listen(_run.Running);

        var old = _activity;
        _activity = null;
        old?.Drop();
        if (_run.Running)
        {
            var mine = _activity = Activities.Begin(Title, Glyph, canCancel: true);
            var ui = Dispatcher.CurrentDispatcher;
            mine.Cancelled.Register(() => ui.BeginInvoke(() => { if (_activity == mine) Stop(); }));
        }
        Look();
    }

    private static string Title => Loc.T(_run.Phase == FocusPhase.Work ? "Focus" : "Break");

    private static void Look()
    {
        Wait.Stop();
        if (!_run.Running) return;
        var now = DateTime.UtcNow;
        var next = _run.At(now, S.FocusTimerWork, S.FocusTimerBreak, S.FocusRepeat);
        if (next != _run)
        {
            var over = _run.Phase;
            _run = next;
            Enter();
            Tell(over);
            return;
        }
        int whole = _run.Phase == FocusPhase.Work ? S.FocusTimerWork : S.FocusTimerBreak, left = _run.MinutesLeft(now);
        _activity?.Report(Title, 1 - Math.Clamp((_run.EndUtc - now) / TimeSpan.FromMinutes(Math.Max(1, whole)), 0, 1), Loc.F("{0} min", left));
        // A moment after the minute, so that it does not wake up just before it.
        Wait.Interval = _run.UntilNextMinute(now) + TimeSpan.FromMilliseconds(50);
        Wait.Start();
    }

    private static void Tell(FocusPhase over)
    {
        System.Media.SystemSounds.Exclamation.Play();
        if (over == FocusPhase.Work)
            NotificationBanners.ShowOwn(Loc.T("Time for a break"), _run.Phase == FocusPhase.Break ? Loc.F("{0} min", _run.MinutesLeft(DateTime.UtcNow)) : "");
        else if (_run.Running) NotificationBanners.ShowOwn(Loc.T("Back to work"), Loc.F("Focus for {0} min", S.FocusTimerWork));
        else NotificationBanners.ShowOwn(Loc.T("The break is over"), Loc.T("Click to start the next round"), () => { if (!Running) Begin(S.FocusTimerWork, S.FocusTimerBreak); });
    }

    // ---------------------------------------------------------------- waking up, a changed clock
    private static void Listen(bool on)
    {
        if (on == _listening) return;
        _listening = on;
        if (on) { SystemEvents.PowerModeChanged += OnPower; SystemEvents.TimeChanged += OnTime; }
        else { SystemEvents.PowerModeChanged -= OnPower; SystemEvents.TimeChanged -= OnTime; }
    }

    private static void OnPower(object sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) Wait.Dispatcher.BeginInvoke(() => Look()); }
    private static void OnTime(object sender, EventArgs e) => Wait.Dispatcher.BeginInvoke(() => Look());

    // ---------------------------------------------------------------- Do Not Disturb
    /// <summary>Only what the timer turned on goes off again; a focus mode or Do Not Disturb the user chose stays.</summary>
    private static void Quiet(bool on)
    {
        if (on == S.FocusTimerTurnedOn) return;
        if (on)
        {
            if (FocusModes.Active != null || SystemStatus.GetDoNotDisturb()) return;
            S.FocusTimerTurnedOn = true;
            SettingsStore.Save(raiseEvent: false);   // first, so that it comes back even if PearUI is ended now
            WorkspaceManager.SetQuiet(true);
            return;
        }
        S.FocusTimerTurnedOn = false;
        if (FocusModes.Active == null && SystemStatus.GetDoNotDisturb()) WorkspaceManager.SetQuiet(false);
    }

    /// <summary>PearUI ends: nobody would turn notifications on again. The timer goes on when it starts again, and turns them off then.</summary>
    private static void Leave()
    {
        if (!S.FocusTimerTurnedOn) return;
        S.FocusTimerTurnedOn = false;
        SettingsStore.Save(raiseEvent: false);
        if (SystemStatus.GetDoNotDisturb()) SystemStatus.SetDoNotDisturb(false, quitting: true);
    }

    // ---------------------------------------------------------------- as actions and in search
    internal static IEnumerable<ShortcutAction> ShortcutActions()
    {
        yield return new() { Id = "focus-timer", Group = "PearUI", Title = "Start or stop the focus timer", Run = _ => { if (Running) Stop(); else Begin(); } };
        yield return new() { Id = "focus-skip", Group = "PearUI", Title = "Focus timer: go to the break or the next round", Run = _ => { if (Running) Skip(); else Begin(); } };
    }

    public static void AddTo(List<SearchResult> to, string query)
    {
        bool starts = query.Length >= 3 && ("focus timer".StartsWith(query, StringComparison.OrdinalIgnoreCase) || "pomodoro".StartsWith(query, StringComparison.OrdinalIgnoreCase));
        int? work = null, pause = null;
        if (!starts && !FocusRun.Read(query, out work, out pause)) return;
        double score = work != null ? 150 : 90;
        SearchResult Row(string title, string about, Action run) => new() { Title = title, Subtitle = about, Category = Loc.T("Timer"), Glyph = Glyph, Score = score -= 0.1, Execute = run };
        if (Running && work == null)
        {
            to.Add(Row(Loc.T("Stop the Focus Timer"), Loc.F("{0} min left", _run.MinutesLeft(DateTime.UtcNow)), Stop));
            to.Add(Row(Loc.T(_run.Phase == FocusPhase.Work ? "Go to the Break" : "Start the Next Round"), null, Skip));
            return;
        }
        int minutes = work ?? S.FocusWorkMinutes, rest = pause ?? S.FocusBreakMinutes;
        to.Add(Row(Loc.F("Focus for {0} min", minutes), Loc.F("Then a break of {0} min", rest), () => Begin(minutes, rest)));
    }
}

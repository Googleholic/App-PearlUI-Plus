using System.Net.NetworkInformation;
using System.Windows.Threading;
using Microsoft.Win32;
using PearUI.Automation;
using PearUI.Core;
using PearUI.Shell;
using PearUI.Widgets;

namespace PearUI.Themes;

/// <summary>
/// Light by day and dark by night (Settings: LookSchedule, off by default). One timer waits for the next change; waking up, a changed clock and a
/// changed setting look again. <see cref="LookPlan"/> says when, <see cref="LookSteps"/> whether there is anything to do. UI thread.
/// </summary>
internal static class LookSchedule
{
    private static AppSettings S => SettingsStore.Current;
    private static readonly DispatcherTimer Wait = new(DispatcherPriority.Background);
    private static Dispatcher _ui;
    private static bool _on, _asking, _windowsDark;
    private static string _unknown;   // a city the weather service doesn't know: not asked for again

    public static void Start()
    {
        if (_ui != null) return;
        _ui = Dispatcher.CurrentDispatcher;
        Wait.Tick += (_, _) => Look();
        SettingsStore.Changed += Look;
        Look();
    }

    /// <summary>"7:00", "19.30".</summary>
    public static bool TryTime(string text, out TimeSpan time) => RuleLogic.TryTime(text, out time);

    /// <summary>What the schedule depends on: when this changes, it applies at once.</summary>
    private static string Signature => (S.LookScheduleWindows ? "Windows " : "") + (S.LookSchedule == "Sun" ? FormattableString.Invariant($"Sun {S.LookLatitude:0.##} {S.LookLongitude:0.##}") : $"Times {S.LookLightAt} {S.LookDarkAt}");

    private static bool HasPlace => S.LookCity.Length > 0 && string.Equals(S.LookCity, S.WeatherCity?.Trim(), StringComparison.OrdinalIgnoreCase);

    private static LookPlan Plan() => S.LookSchedule switch
    {
        "Times" when TryTime(S.LookLightAt, out var light) && TryTime(S.LookDarkAt, out var dark) => LookPlan.AtTimes(light, dark, TimeZoneInfo.Local),
        "Sun" when HasPlace => LookPlan.WithSun(S.LookLatitude, S.LookLongitude),
        _ => null,
    };

    private static void Look()
    {
        Wait.Stop();
        bool on = S.LookSchedule is "Times" or "Sun";
        if (on != _on) Listen(on);
        if (!on)
        {
            if (S.LookAppliedFor.Length > 0) End();
            return;
        }
        if (S.LookSchedule == "Sun" && !HasPlace) FindPlace();
        if (Plan() is not { } plan) return;

        var now = DateTime.UtcNow;
        string signature = Signature;
        var (dark, applied) = LookSteps.Now(plan, now, S.LookAppliedFor == signature ? S.LookApplied?.ToUniversalTime() : null);
        if (dark is { } d) Apply(d, applied, signature);
        else if (applied != S.LookApplied?.ToUniversalTime()) { S.LookApplied = applied; SettingsStore.Save(raiseEvent: false); }

        if (plan.Next(now) is not { } next) return;
        // A timer can't wait for weeks (the sun stays up that long in the far north), and rounding must not wake it just before the time.
        var wait = next.At - DateTime.UtcNow + TimeSpan.FromSeconds(1);
        Wait.Interval = wait < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : wait > TimeSpan.FromDays(7) ? TimeSpan.FromDays(7) : wait;
        Wait.Start();
    }

    private static void Apply(bool dark, DateTime? applied, string signature)
    {
        if (S.LookAppliedFor.Length == 0) S.LookThemeBefore = S.Theme ?? "System";
        S.LookApplied = applied;
        S.LookAppliedFor = signature;
        bool windows = S.LookScheduleWindows;
        if (windows && SystemStatus.IsSystemDark() != dark) SystemStatus.SetSystemDark(dark);
        _windowsDark = SystemStatus.IsSystemDark();
        // Someone who lets PearUI follow Windows keeps that while Windows changes too.
        S.Theme = windows && _windowsDark == dark && S.Theme is not ("Light" or "Dark") ? "System" : dark ? "Dark" : "Light";
        SettingsStore.Save(raiseEvent: false);
        // Not from inside the event this may have been called from.
        _ui.BeginInvoke(DispatcherPriority.Background, () => SettingsStore.Save());
    }

    /// <summary>Switched off: a PearUI that followed Windows does so again.</summary>
    private static void End()
    {
        if (S.LookThemeBefore is not ("Light" or "Dark")) S.Theme = "System";
        S.LookThemeBefore = S.LookAppliedFor = "";
        S.LookApplied = null;
        SettingsStore.Save(raiseEvent: false);
        _ui.BeginInvoke(DispatcherPriority.Background, () => SettingsStore.Save());
    }

    // ---------------------------------------------------------------- news from Windows, only while it is on
    private static void Listen(bool on)
    {
        _on = on;
        if (on)
        {
            _windowsDark = SystemStatus.IsSystemDark();
            SystemEvents.PowerModeChanged += OnPower;
            SystemEvents.TimeChanged += OnTime;
            SystemEvents.UserPreferenceChanged += OnPreference;
            NetworkChange.NetworkAvailabilityChanged += OnNetwork;
            return;
        }
        SystemEvents.PowerModeChanged -= OnPower;
        SystemEvents.TimeChanged -= OnTime;
        SystemEvents.UserPreferenceChanged -= OnPreference;
        NetworkChange.NetworkAvailabilityChanged -= OnNetwork;
    }

    private static void Post(Action act) => _ui.BeginInvoke(DispatcherPriority.Background, act);
    private static void OnPower(object sender, PowerModeChangedEventArgs e) { if (e.Mode == PowerModes.Resume) Post(Look); }
    private static void OnTime(object sender, EventArgs e) => Post(() => { TimeZoneInfo.ClearCachedData(); Look(); });
    private static void OnNetwork(object sender, NetworkAvailabilityEventArgs e) { if (e.IsAvailable) Post(() => { if (_on && S.LookSchedule == "Sun" && !HasPlace) Look(); }); }

    /// <summary>
    /// Windows was changed by hand (its Settings, "Toggle Dark Mode"). Someone who had PearUI follow Windows expects it to follow now too,
    /// although the schedule had to choose light or dark itself.
    /// </summary>
    private static void OnPreference(object sender, UserPreferenceChangedEventArgs e) => Post(() =>
    {
        bool dark = SystemStatus.IsSystemDark();
        if (!_on || dark == _windowsDark) return;
        _windowsDark = dark;
        string theme = dark ? "Dark" : "Light";
        if (S.LookThemeBefore is "Light" or "Dark" || S.Theme is not ("Light" or "Dark") || S.Theme == theme) return;
        S.Theme = theme;
        SettingsStore.Save();
    });

    // ---------------------------------------------------------------- where the city is
    private static async void FindPlace()
    {
        string city = S.WeatherCity?.Trim() ?? "";
        if (_asking || city.Length == 0 || city == _unknown) return;
        _asking = true;
        try
        {
            var (_, latitude, longitude) = await WeatherService.PlaceAsync(city, CancellationToken.None);
            (S.LookCity, S.LookLatitude, S.LookLongitude) = (city, latitude, longitude);
            SettingsStore.Save(raiseEvent: false);
        }
        catch (KeyNotFoundException) { _unknown = city; }
        catch (Exception quiet)
        {
            // No internet, or no answer: again when there is a network, after sleep, when a setting changes, or else in an hour.
            ErrorLog.Note(quiet);
            if (_on && !Wait.IsEnabled) { Wait.Interval = TimeSpan.FromHours(1); Wait.Start(); }
        }
        finally { _asking = false; }
        if (HasPlace || !string.Equals(city, S.WeatherCity?.Trim())) Look();
    }

    // ---------------------------------------------------------------- as an action
    internal static IEnumerable<ShortcutAction> ShortcutActions()
    {
        yield return new()
        {
            Id = "look-schedule", Group = "PearUI", Title = "Turn the light and dark schedule on or off",
            Run = _ =>
            {
                bool on = S.LookSchedule is "Times" or "Sun";
                S.LookSchedule = on ? "Off" : string.IsNullOrWhiteSpace(S.WeatherCity) ? "Times" : "Sun";
                SettingsStore.Save();
                ShortcutToast.Show(null, Loc.T(on ? "Light and dark schedule off" : "Light and dark schedule on"));
            },
        };
    }
}

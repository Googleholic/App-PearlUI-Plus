namespace PearUI.Core;

/// <summary>Settings of the focus timer, the light and dark schedule, the Dock's volume wheel and the newer widgets, kept apart from Settings.cs so upstream changes merge easily.</summary>
public partial class AppSettings
{
    /// <summary>The mouse wheel over a running app in the Dock changes that app's volume.</summary>
    public bool DockVolumeWheel { get; set; } = true;

    /// <summary>The focus timer's parts, in minutes.</summary>
    public int FocusWorkMinutes { get; set; } = 25;
    public int FocusBreakMinutes { get; set; } = 5;
    /// <summary>The next round starts by itself after the break.</summary>
    public bool FocusRepeat { get; set; }
    /// <summary>Do Not Disturb while working.</summary>
    public bool FocusQuiet { get; set; }
    /// <summary>The timer that runs: "Work" or "Break", when it ends and how long its parts are, so that it goes on after a restart.</summary>
    public string FocusTimerPhase { get; set; } = "";
    public DateTime? FocusTimerEnd { get; set; }
    public int FocusTimerWork { get; set; }
    public int FocusTimerBreak { get; set; }
    /// <summary>Do Not Disturb is on because of the timer: it has to go off again, also after a restart.</summary>
    public bool FocusTimerTurnedOn { get; set; }

    /// <summary>Light and dark by themselves: "Off", "Times" or "Sun".</summary>
    public string LookSchedule { get; set; } = "Off";
    public string LookLightAt { get; set; } = "07:00";
    public string LookDarkAt { get; set; } = "19:00";
    /// <summary>The schedule changes Windows' own setting too, for every app.</summary>
    public bool LookScheduleWindows { get; set; }
    /// <summary>Where the weather's city is, for sunrise and sunset. Asked for once per city.</summary>
    public string LookCity { get; set; } = "";
    public double LookLatitude { get; set; }
    public double LookLongitude { get; set; }
    /// <summary>The change (UTC) that was carried out last, and the schedule it belonged to: what the user chose since stays until the next one.</summary>
    public DateTime? LookApplied { get; set; }
    public string LookAppliedFor { get; set; } = "";
    /// <summary>The theme from before the schedule was switched on.</summary>
    public string LookThemeBefore { get; set; } = "";

    /// <summary>The folder the Photos widgets show.</summary>
    public string PhotosFolder { get; set; } = "";
    /// <summary>What each Pinned Window widget shows, by the widget's id.</summary>
    public Dictionary<string, PinnedWindow> PinnedWindows { get; set; } = new();
}

/// <summary>A window as Windows knows it until it is closed. Its process too: Windows gives the number of a closed window to a new one.</summary>
public sealed class PinnedWindow
{
    public long Window { get; set; }
    public uint Process { get; set; }
    public string App { get; set; } = "";
}

using System.IO;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PearUI.Core;

namespace PearUI.Finder;

/// <summary>Reads the folder that is about to be opened, so that opening it only has to show it. See <see cref="ReadAhead{T}"/>.</summary>
internal sealed partial class FinderWindow
{
    private const int Rest = 60;   // ms the pointer stays on a folder before it is read: passing over one costs nothing

    private static readonly ReadAhead<List<FinderItem>> Ahead = new();
    private static readonly string SystemDrive = Path.GetPathRoot(Environment.SystemDirectory);

    private DispatcherTimer _rest;
    private string _restsOn;

    /// <summary>The folders in a list are read as the pointer rests on them, and at the first click of a double-click.</summary>
    private void ReadAheadIn(ListBox list)
    {
        list.PreviewMouseMove += (_, e) => RestOn(e.LeftButton == MouseButtonState.Released && ItemFrom(e.OriginalSource) is { IsDir: true, IsDrive: false } it ? it.Path : null);
        list.MouseLeave += (_, _) => RestOn(null);
        list.SelectionChanged += (_, _) => { if (!_quiet && list.SelectedItems.Count == 1 && list.SelectedItem is FinderItem { IsDir: true, IsDrive: false } it) ReadSoon(it.Path); };
    }

    private void RestOn(string folder)
    {
        if (folder == _restsOn) return;
        _restsOn = folder;
        if (_rest == null)
        {
            _rest = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Rest) };
            _rest.Tick += (_, _) => { _rest.Stop(); if (_restsOn != null) ReadSoon(_restsOn); };
        }
        _rest.Stop();
        if (folder != null) _rest.Start();
    }

    /// <summary>Only on a drive that is awake anyway: the one that is shown, or Windows' own. Pointing at something must not start a sleeping disk.</summary>
    private void ReadSoon(string folder)
    {
        if (!SettingsStore.Current.FinderReadAhead || IsSpecial(folder) || InTrash) return;
        string place = Disk.PlaceOf(folder);
        if (!Same(place, SystemDrive) && (IsVirtual || !Same(place, Disk.PlaceOf(_path)))) return;
        BeginRead(folder, _showHidden);
    }

    private static void BeginRead(string folder, bool hidden) => Ahead.Begin(folder, hidden, wanted =>
        // Looking into a folder in the cloud can fetch what is in it.
        CloudFiles.LocalDrive(folder) == null || CloudFiles.InCloud(folder) || !Directory.Exists(folder) ? null : ReadFolder(folder, hidden, wanted));

    /// <summary>A new window: its first folder is read while the window is still being made.</summary>
    private static void ReadFirst(string folder)
    {
        if (SettingsStore.Current.FinderReadAhead && !IsSpecial(folder)) BeginRead(folder, false);
    }

    /// <summary>What the first window would otherwise wait for: how its icons and rows look is worked out once, while nothing else is going on.</summary>
    public static void Warm()
    {
        if (_instance != null || !SettingsStore.Current.FinderReadAhead || !(SettingsStore.Current.FinderOnWinE || SettingsStore.Current.FoldersInFinder)) return;
        try { _ = Icons.Value; _ = Rows.Value; } catch (Exception quiet) { ErrorLog.Note(quiet); }
    }

    private static readonly Lazy<System.Windows.DataTemplate> Icons = new(IconTemplate), Rows = new(RowTemplate);
}

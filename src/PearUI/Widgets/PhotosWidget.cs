using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PearUI.Core;
using PearUI.Finder;
using PearUI.Native;
using PearUI.Settings;
using PearUI.Shell;

namespace PearUI.Widgets;

/// <summary>
/// Pictures from a folder on this PC, another one every hour or with a click. Read at the size they are shown. Pictures that are only in the
/// cloud are left there: showing one would download it.
/// </summary>
internal sealed class PhotosWidget : WidgetContent
{
    private const int MostPictures = 5000, MostFolders = 500;
    private static readonly TimeSpan Stays = TimeSpan.FromHours(1);

    private readonly PhotoDeck _deck = new(new Random());
    private readonly Border _picture = new() { CornerRadius = new CornerRadius(12), Margin = new Thickness(8) };
    private readonly TextBlock _hint = Label(12, FontWeights.Normal, "Brush.SecondaryText");
    private string _folder;      // the one the deck was filled from
    private DateTime _readAt, _changeAt = DateTime.MinValue;
    private bool _busy, _again, _gone;

    public PhotosWidget(string size) : base(size)
    {
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.TextAlignment = TextAlignment.Center;
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.Margin = new Thickness(Pad);
        RenderOptions.SetBitmapScalingMode(_picture, BitmapScalingMode.HighQuality);
        var root = new Grid();
        root.Children.Add(_picture);
        root.Children.Add(_hint);
        Root = root;
        AccessibleName = Loc.T("Photos");
    }

    public override string Kind => "Photos";

    /// <summary>Until the next picture; Update looks at the time itself, because a widget that was hidden is updated when it shows again.</summary>
    public override TimeSpan? Interval => _changeAt - DateTime.Now is var left && left > TimeSpan.FromSeconds(1) && left <= Stays ? left : Stays;

    public override void Update(DateTime now)
    {
        if (now >= _changeAt || _changeAt - now > Stays || _folder != SettingsStore.Current.PhotosFolder) Next();
    }

    public override void OnClick()
    {
        if (string.IsNullOrEmpty(SettingsStore.Current.PhotosFolder)) Choose(); else Next();
    }

    public override void Dispose() => _gone = true;

    public override List<GlassMenu.Entry> MenuEntries() => new()
    {
        new("Next Photo", Action: Next, Enabled: _deck.Count > 1),
        new("Choose Folder…", Action: Choose),
    };

    private async void Choose()
    {
        if (await Pick.Folder(Loc.T("Choose a folder with photos")) is not { } folder) return;
        SettingsStore.Current.PhotosFolder = folder;
        SettingsStore.Save(raiseEvent: false);
        if (!_gone) Next();
    }

    private async void Next()
    {
        if (_busy) { _again |= _folder != SettingsStore.Current.PhotosFolder; return; }
        if (_gone) return;
        _busy = true;
        try
        {
            _changeAt = DateTime.Now + Stays;
            string folder = SettingsStore.Current.PhotosFolder ?? "";
            if (folder.Length == 0) { _folder = folder; Say(Loc.T("Click to choose a folder with photos.")); return; }
            if (folder != _folder || DateTime.Now - _readAt >= Stays || DateTime.Now < _readAt)
            {
                var (files, problem) = await Task.Run(() => Read(folder));
                if (_gone) return;
                if (folder != _folder) _deck.Fill(Array.Empty<string>());
                (_folder, _readAt) = (folder, DateTime.Now);
                _deck.Fill(files);
                if (problem != null) { Say(problem); return; }
            }
            double scale = VisualTreeHelper.GetDpi(_picture).DpiScaleX;
            var size = WidgetLayout.SizeOf(Kind, Size);
            int width = (int)Math.Ceiling((size.Width - 16) * scale), height = (int)Math.Ceiling((size.Height - 16) * scale);
            for (int tries = 0; tries < 8 && _deck.Next() is { } file; tries++)
            {
                var picture = await Task.Run(() => Decode(file, width, height));
                if (_gone) return;
                if (picture == null) { _deck.Drop(file); continue; }   // damaged, no decoder, or gone to the cloud since
                _picture.Background = new ImageBrush(picture) { Stretch = Stretch.UniformToFill };
                _hint.Visibility = Visibility.Collapsed;
                AccessibleName = Loc.T("Photos") + ", " + Path.GetFileNameWithoutExtension(file);
                return;
            }
            Say(Loc.T("No photos in this folder."));
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
        finally { _busy = false; }
        if (_again) { _again = false; Next(); }   // another folder was chosen meanwhile
    }

    private void Say(string text)
    {
        _picture.Background = null;
        _hint.Text = text;
        _hint.Visibility = Visibility.Visible;
        AccessibleName = Loc.T("Photos") + ", " + text;
    }

    /// <summary>The pictures in a folder and the folders in it, without opening any of them.</summary>
    private static (List<string> Files, string Problem) Read(string folder)
    {
        var files = new List<string>();
        try
        {
            if (!Directory.Exists(folder)) return (files, Loc.T("This folder is not there."));
            if (CloudFiles.LocalDrive(folder) == null) return (files, Loc.T("Choose a folder on this PC's own drives."));
            var todo = new Queue<string>();
            todo.Enqueue(folder);
            for (int seen = 0; todo.Count > 0 && seen < MostFolders && files.Count < MostPictures; seen++)
            {
                try
                {
                    foreach (var f in new DirectoryInfo(todo.Dequeue()).EnumerateFileSystemInfos())
                    {
                        if ((f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0 || CloudFiles.IsPlaceholder(f.Attributes)) continue;
                        if ((f.Attributes & FileAttributes.Directory) != 0)
                        {
                            if (!CloudFiles.IsFarFolder(f.Attributes) && !CloudFiles.IsLink(f.FullName, f.Attributes)) todo.Enqueue(f.FullName);
                        }
                        else if (PhotoDeck.IsPicture(f.Name)) files.Add(f.FullName);
                        if (files.Count >= MostPictures) break;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // one folder that is closed to us
            }
            return (files, files.Count == 0 ? Loc.T("No photos in this folder.") : null);
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); return (files, Loc.T("This folder can't be read.")); }
    }

    /// <summary>Just large enough to cover the widget, the right way up. Null when it can't be shown.</summary>
    private static BitmapSource Decode(string file, int width, int height)
    {
        try
        {
            if (CloudFiles.Is(file)) return null;   // asked again: it may have been moved to the cloud since the folder was read
            using var from = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(from, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.None).Frames[0];
            int turn = 0;
            try { turn = (frame.Metadata as BitmapMetadata)?.GetQuery("System.Photo.Orientation") is ushort o ? o switch { 3 or 4 => 180, 5 or 8 => 270, 6 or 7 => 90, _ => 0 } : 0; } catch { }
            bool side = turn is 90 or 270;
            int decode = PhotoDeck.DecodeWidth(frame.PixelWidth, frame.PixelHeight, side ? height : width, side ? width : height);
            from.Position = 0;
            var picture = new BitmapImage();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            picture.DecodePixelWidth = decode;
            picture.StreamSource = from;
            picture.EndInit();
            BitmapSource done = turn == 0 ? picture : new CachedBitmap(new TransformedBitmap(picture, new RotateTransform(turn)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            done.Freeze();
            return done;
        }
        catch { return null; }
    }
}

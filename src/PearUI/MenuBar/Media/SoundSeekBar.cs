using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using PearUI.Core;

namespace PearUI.MenuBar;

/// <summary>
/// The place in the song and the sound in one: bars stand on the line that shows how far the song is, bright up to there and
/// faint after it. Click or drag anywhere on it to go to that place.
/// </summary>
internal sealed class SoundSeekBar : FrameworkElement
{
    private const double Line = 4, BarsHeight = 34, Below = 7, Gap = 3;

    private readonly float[] _now = new float[SoundListener.Bars], _shown = new float[SoundListener.Bars];
    private SoundListener _listener;
    private bool _moving, _wanted, _dragging;
    private TimeSpan _lastFrame;
    private double _fraction;

    /// <summary>The place was dragged to (0 to 1), and whether the button was let go there.</summary>
    public event Action<double, bool> Sought;
    /// <summary>How strong the low notes are, 0 to 1, with every frame.</summary>
    public event Action<double> Beat;

    public bool CanSeek { get; set; }
    public bool Dragging => _dragging;
    public Brush Ink { get; set; } = Brushes.White;
    public Brush Faint { get; set; } = Brushes.Gray;

    public SoundSeekBar() => Cursor = Cursors.Hand;

    public double Fraction
    {
        get => _fraction;
        set { value = Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1); if (Math.Abs(value - _fraction) < 0.0005) return; _fraction = value; InvalidateVisual(); }
    }

    /// <summary>The bars move while this is on. Off, they sink to the line and nothing is measured or drawn any more.</summary>
    public bool Listening
    {
        set
        {
            _wanted = value && SettingsStore.Current.MediaBars && !Efficiency.Active && SystemParameters.ClientAreaAnimation;
            if (_wanted)
            {
                _listener ??= new SoundListener();
                if (!_moving) { _moving = true; _lastFrame = TimeSpan.Zero; CompositionTarget.Rendering += OnFrame; }
            }
            else { _listener?.Dispose(); _listener = null; }
        }
    }

    /// <summary>For good: the player closes.</summary>
    public void End()
    {
        Listening = false;
        if (_moving) { _moving = false; CompositionTarget.Rendering -= OnFrame; }
    }

    private void OnFrame(object sender, EventArgs e)
    {
        var at = ((RenderingEventArgs)e).RenderingTime;
        if (_lastFrame != TimeSpan.Zero && at - _lastFrame < TimeSpan.FromMilliseconds(15)) return;   // 60 a second are plenty, whatever the display can do
        double seconds = _lastFrame == TimeSpan.Zero ? 0.016 : (at - _lastFrame).TotalSeconds;
        _lastFrame = at;

        if (_listener != null) _listener.Read(_now); else Array.Clear(_now);
        float most = 0, low = 0;
        for (int i = 0; i < _shown.Length; i++)
        {
            _shown[i] = SoundMath.Follow(_shown[i], _now[i], seconds);
            most = Math.Max(most, _shown[i]);
            if (i < 6) low += _shown[i] / 6;
        }
        Beat?.Invoke(low);
        InvalidateVisual();
        if (!_wanted && most < 0.01)
        {
            Array.Clear(_shown);
            _moving = false;
            CompositionTarget.Rendering -= OnFrame;
        }
    }

    protected override Size MeasureOverride(Size available) =>
        new(double.IsInfinity(available.Width) ? 200 : available.Width, (SettingsStore.Current.MediaBars ? BarsHeight : Below) + Line + Below);

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, line = ActualHeight - Below - Line, done = w * _fraction;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));   // the whole height can be clicked
        int n = _shown.Length;
        double step = (w + Gap) / n, bar = step - Gap;
        for (int i = 0; i < n; i++)
        {
            double h = _shown[i] * (BarsHeight - Gap);
            if (h < 1) continue;
            double x = i * step;
            dc.PushOpacity(x + bar / 2 <= done ? 1 : 0.45);
            dc.DrawRoundedRectangle(Ink, null, new Rect(x, line - Gap - h, bar, h), bar / 2, Math.Min(bar / 2, h / 2));
            dc.Pop();
        }
        dc.DrawRoundedRectangle(Faint, null, new Rect(0, line, w, Line), Line / 2, Line / 2);
        if (done > 0) dc.DrawRoundedRectangle(Ink, null, new Rect(0, line, Math.Max(Line, done), Line), Line / 2, Line / 2);
        if (CanSeek && (IsMouseOver || _dragging)) dc.DrawEllipse(Ink, null, new Point(Math.Clamp(done, 5, Math.Max(5, w - 5)), line + Line / 2), 5.5, 5.5);
    }

    protected override void OnMouseEnter(MouseEventArgs e) => InvalidateVisual();
    protected override void OnMouseLeave(MouseEventArgs e) => InvalidateVisual();

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        if (!CanSeek) return;
        _dragging = true;
        CaptureMouse();
        Go(e, false);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) { if (_dragging) Go(e, false); }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        Go(e, true);
        _dragging = false;
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) => _dragging = false;

    private void Go(MouseEventArgs e, bool letGo)
    {
        if (ActualWidth <= 0) return;
        Fraction = e.GetPosition(this).X / ActualWidth;
        Sought?.Invoke(Fraction, letGo);
    }
}

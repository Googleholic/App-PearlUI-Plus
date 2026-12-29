using PearUI.Finder;
using Xunit;

namespace PearUI.Tests;

/// <summary>Folders read before they are opened: used once, and only while what was read is still true.</summary>
public class ReadAheadTests
{
    private static readonly DateTime Then = new(2026, 1, 1);
    private static void Until(Func<bool> so) => Assert.True(SpinWait.SpinUntil(so, 10_000));

    [Fact]
    public void What_was_read_is_used_once()
    {
        var ahead = new ReadAhead<string>(stamp: _ => Then);
        var read = new ManualResetEventSlim();
        ahead.Begin(@"Q:\a\", false, _ => { read.Set(); return "list"; });
        Assert.True(read.Wait(10_000));
        Assert.Null(ahead.Take(@"Q:\a", true));   // with the hidden files it is another list
        Assert.Equal("list", ahead.Take(@"q:\A", false));
        Assert.Null(ahead.Take(@"Q:\a", false));
    }

    [Fact]
    public void A_folder_that_changed_is_read_again()
    {
        var stamp = Then;
        int stamps = 0;
        var ahead = new ReadAhead<string>(stamp: _ => { Interlocked.Increment(ref stamps); return stamp; });
        ahead.Begin(@"Q:\a", false, _ => "list");
        Until(() => stamps == 1);
        stamp = Then.AddSeconds(1);
        Assert.Null(ahead.Take(@"Q:\a", false));
    }

    [Fact]
    public void Old_listings_are_let_go_of()
    {
        var ahead = new ReadAhead<string>(fresh: 100, stamp: _ => Then);
        ahead.Begin(@"Q:\a", false, _ => "list");
        Assert.Equal(1, ahead.Count);
        Until(() => ahead.Count == 0);
        Assert.Null(ahead.Take(@"Q:\a", false));
    }

    [Fact]
    public void One_that_is_being_read_is_waited_for()
    {
        var ahead = new ReadAhead<string>(stamp: _ => Then);
        using var started = new ManualResetEventSlim();
        using var go = new ManualResetEventSlim();
        ahead.Begin(@"Q:\slow", false, _ => { started.Set(); go.Wait(); return "list"; });
        Assert.True(started.Wait(10_000));
        var taken = Task.Run(() => ahead.Take(@"Q:\slow", false));
        go.Set();
        Assert.True(taken.Wait(10_000));
        Assert.Equal("list", taken.Result);
    }

    [Fact]
    public void Only_a_few_are_kept_and_the_ones_let_go_of_stop()
    {
        var ahead = new ReadAhead<string>(most: 2, stamp: _ => Then);
        var stopped = new ManualResetEventSlim();
        var started = new ManualResetEventSlim();
        ahead.Begin(@"Q:\1", false, wanted => { started.Set(); while (wanted()) Thread.Sleep(1); stopped.Set(); return "half"; });
        Assert.True(started.Wait(10_000));
        foreach (string name in new[] { "2", "3" })
        {
            using var read = new ManualResetEventSlim();
            ahead.Begin(@"Q:\" + name, false, _ => { read.Set(); return name; });
            Assert.True(read.Wait(10_000));
        }
        Assert.True(stopped.Wait(10_000));
        Assert.Equal(2, ahead.Count);
        Assert.Null(ahead.Take(@"Q:\1", false));
        Assert.Equal("3", ahead.Take(@"Q:\3", false));
    }

    [Fact]
    public void An_error_is_left_to_the_window()
    {
        var ahead = new ReadAhead<string>(stamp: _ => Then);
        using var read = new ManualResetEventSlim();
        ahead.Begin(@"Q:\a", false, _ => { read.Set(); throw new UnauthorizedAccessException(); });
        Assert.True(read.Wait(10_000));
        Assert.Null(ahead.Take(@"Q:\a", false));
    }
}

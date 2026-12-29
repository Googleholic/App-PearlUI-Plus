using System.ComponentModel;
using PearUI.Launcher;

namespace PearUI.Index;

/// <summary>One drive that is followed: its table is read once, and after that Windows says what changes.</summary>
internal sealed class FollowedDrive
{
    /// <summary>Changes are taken in together: a program that writes a thousand files is one piece of work, not a thousand.</summary>
    private static readonly TimeSpan Gather = TimeSpan.FromSeconds(2), Again = TimeSpan.FromMinutes(10);

    private readonly CancellationToken _stop;
    private readonly Action _changed;
    private volatile DriveIndex _index;

    public string Root { get; }
    public string Device { get; private set; }
    public uint Serial { get; private set; }
    public DriveIndex Index => _index;

    /// <param name="changed">It became ready, or is not any more.</param>
    public FollowedDrive(string root, Action changed, CancellationToken stop)
    {
        (Root, _changed, _stop) = (root, changed, stop);
        new Thread(Follow) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Drive " + root[..1] }.Start();
    }

    private void Follow()
    {
        var buffer = GC.AllocateUninitializedArray<byte>(256 << 10, pinned: true);
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                using var volume = Volume.Of(Root);
                (Device, Serial) = (volume.Device, volume.Serial);
                var (journal, next) = volume.JournalNow();   // first, so that nothing is missed while the table is read
                _index = new DriveIndex(Root, volume.ReadTable(_stop), volume);
                GC.Collect(2, GCCollectionMode.Aggressive, true, true);   // what was only needed for putting it in order
                _changed();
                while (!_index.Worn && volume.Changes(journal, ref next, buffer, out bool more) is { } changes)
                {
                    _index.Apply(changes);
                    if (_stop.WaitHandle.WaitOne(more ? TimeSpan.Zero : Gather)) return;
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or Win32Exception or UnauthorizedAccessException or OverflowException or OutOfMemoryException)
            {
                // The drive is gone or can't be read. PearUI does without meanwhile.
                _index = null;
                _changed();
                if (_stop.WaitHandle.WaitOne(Again)) return;
            }
        }
    }
}

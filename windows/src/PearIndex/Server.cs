using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using PearUI.Launcher;
using static PearUI.Launcher.IndexProtocol;

namespace PearUI.Index;

/// <summary>
/// Answers PearUI over a pipe. Only the user it was switched on by, administrators and Windows itself get in, and nobody from the network. The service sees
/// every file, so it takes on the rights of whoever asks before it says that one is there: they hear of nothing that they could not find themselves.
/// </summary>
internal sealed class Server
{
    private const int AtOnce = 8, MostWaiting = 3;
    private static readonly TimeSpan ToAsk = TimeSpan.FromSeconds(10), ToWait = TimeSpan.FromMinutes(10);

    private readonly CancellationToken _stop;
    private readonly PipeSecurity _who = new();
    private readonly List<FollowedDrive> _drives;
    private readonly object _gate = new();
    private TaskCompletionSource _news = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _waiting;

    public Server(SecurityIdentifier user, CancellationToken stop)
    {
        _stop = stop;
        _who.SetAccessRuleProtection(true, false);
        _who.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null), PipeAccessRights.FullControl, AccessControlType.Deny));
        _who.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), PipeAccessRights.FullControl, AccessControlType.Allow));
        _who.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), PipeAccessRights.ReadWrite, AccessControlType.Allow));
        _who.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        _drives = Volume.Fixed().Select(root => new FollowedDrive(root, News, stop)).ToList();
    }

    public Task Run() => Task.WhenAll(Enumerable.Range(0, AtOnce).Select(_ => Task.Run(Listen)));

    private void News()
    {
        TaskCompletionSource was;
        lock (_gate) (was, _news) = (_news, new(TaskCreationOptions.RunContinuationsAsynchronously));
        was.SetResult();
    }

    private async Task Listen()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var pipe = NamedPipeServerStreamAcl.Create(Pipe, PipeDirection.InOut, AtOnce, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 65536, _who);
                while (true)
                {
                    await pipe.WaitForConnectionAsync(_stop);
                    try { await Answer(pipe); }
                    catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or UnauthorizedAccessException or InvalidOperationException) { }
                    _stop.ThrowIfCancellationRequested();
                    pipe.Disconnect();
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                try { await Task.Delay(TimeSpan.FromMinutes(1), _stop); } catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task Answer(NamedPipeServerStream pipe)
    {
        using var slow = CancellationTokenSource.CreateLinkedTokenSource(_stop);
        slow.CancelAfter(ToAsk);
        var q = ReadQuestion(await Receive(pipe, LongestQuestion, slow.Token));
        byte[] answer;
        switch (q.Ask)
        {
            case Ask.Status: answer = await Status(q.Wait); break;
            case Ask.Search: answer = WriteHits(Search(pipe, q)); break;
            default: answer = WriteSizes(Sizes(pipe, q.Folders)); break;
        }
        // A new limit: waiting for the drives to be read may have taken longer than the first allows.
        using var late = CancellationTokenSource.CreateLinkedTokenSource(_stop);
        late.CancelAfter(ToAsk);
        await pipe.WriteAsync(answer, late.Token);
        // Until the other side has read it and hangs up: hanging up here would throw away what it has not read.
        _ = await pipe.ReadAsync(new byte[1], late.Token);
    }

    /// <param name="wait">Say it when all drives have been read, so that PearUI does not have to ask again and again.</param>
    private async Task<byte[]> Status(bool wait)
    {
        bool may = wait && Interlocked.Increment(ref _waiting) <= MostWaiting;
        try
        {
            var until = Task.Delay(may ? ToWait : TimeSpan.Zero, _stop);
            while (true)
            {
                Task news;
                lock (_gate) news = _news.Task;
                if (!may || _drives.All(d => d.Index != null) || until.IsCompleted) break;
                await Task.WhenAny(news, until);
            }
        }
        finally { if (wait) Interlocked.Decrement(ref _waiting); }
        return WriteStatus(_drives.Select(d => new Drive(d.Root, d.Index != null, d.Index?.Names ?? 0)).ToList());
    }

    private List<FileHit> Search(NamedPipeServerStream pipe, Question q)
    {
        var drive = _drives.Find(d => d.Root == q.Drive);
        if (drive?.Index is not { } index) return new();
        var found = index.Search(q.Words, Math.Min(q.Most * 2, MostHits * 2), _stop);
        var seen = new List<FileHit>();
        pipe.RunAsClient(() =>
        {
            foreach (var hit in found)
            {
                if (seen.Count >= q.Most) break;
                if (GetFileAttributesW(drive.Device + hit.Path[3..]) != uint.MaxValue) seen.Add(hit);
            }
        });
        return seen;
    }

    private Size?[] Sizes(NamedPipeServerStream pipe, string[] folders)
    {
        var records = new (FollowedDrive Drive, uint Record)[folders.Length];
        var about = new uint[13];
        pipe.RunAsClient(() =>
        {
            for (int i = 0; i < folders.Length; i++)
            {
                string f = folders[i];
                if (f.Length < 3 || f[1] != ':' || f[2] != '\\' || _drives.Find(d => char.ToUpperInvariant(f[0]) == d.Root[0]) is not { Index: not null } drive) continue;
                // Opened with the rights of who asks, to look at what is in it: whoever can't do that is not told how much it is.
                using var h = CreateFileW(drive.Device + f[3..].TrimEnd('\\'), 1 | 0x80, 7, 0, 3, 0x02000000 | 0x00200000, 0);
                if (h.IsInvalid || !GetFileInformationByHandle(h, about) || (about[0] & 0x400) != 0 /* a link, or one of a cloud's */ || about[7] != drive.Serial) continue;
                records[i] = (drive, about[12]);
            }
        });
        return Array.ConvertAll(records, r => r.Drive?.Index?.In(r.Record) is { } s ? new Size(s.Size, s.Online, s.Far > 0) : (Size?)null);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetFileAttributesW(string path);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint like);
    /// <summary>BY_HANDLE_FILE_INFORMATION: 13 numbers; the drive's is the eighth, the file's the last two.</summary>
    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle h, [Out] uint[] about);
}

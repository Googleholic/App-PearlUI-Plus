using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Principal;
using Microsoft.Win32;
using PearUI.Core;
using PearUI.Finder;

namespace PearUI.Launcher;

/// <summary>
/// The drive index service (PearIndex.exe), seen from PearUI: whether it is there, switching it on and off, and asking it. It is off until it is switched
/// on in Settings → Search. Whenever it does not answer, PearUI does what it does without it.
/// </summary>
internal static class DriveIndexService
{
    private const int Connecting = 300;   // ms
    private static readonly TimeSpan Answering = TimeSpan.FromSeconds(5), Ready = TimeSpan.FromMinutes(11);
    private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "PearIndex.exe");

    private static volatile IndexProtocol.Drive[] _drives = Array.Empty<IndexProtocol.Drive>();
    private static int _looking;

    /// <summary>Another version of it is running than this PearUI goes with.</summary>
    public static bool Outdated { get; private set; }

    /// <summary>It can be switched on: this PearUI came with it.</summary>
    public static bool Available => File.Exists(Program);

    /// <summary>It is switched on. That is a matter of the PC, not of a setting that could say something else.</summary>
    public static bool On
    {
        get
        {
            try { using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + IndexProtocol.Service); return key != null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
        }
    }

    public static IReadOnlyList<IndexProtocol.Drive> Drives => _drives;

    /// <summary>A drive's entry, once its names and sizes are there.</summary>
    public static IndexProtocol.Drive? For(string root) => _drives.FirstOrDefault(d => d.Ready && string.Equals(d.Root, root, StringComparison.OrdinalIgnoreCase)) is { Root: not null } d ? d : null;

    /// <summary>What it has to offer changed. On any thread.</summary>
    public static event Action Changed;

    /// <summary>Finds out whether it runs. While it is still reading, it says itself when it is done.</summary>
    public static async void Look()
    {
        if (Interlocked.Exchange(ref _looking, 1) != 0) return;
        try
        {
            if (!await Task.Run(() => On)) { Outdated = false; Take(Array.Empty<IndexProtocol.Drive>()); return; }
            var drives = await Status(false);
            if (drives != null && drives.Any(d => !d.Ready)) { Take(drives); drives = await Status(true) ?? drives; }
            Take(drives ?? Array.Empty<IndexProtocol.Drive>());
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
        finally { Volatile.Write(ref _looking, 0); }
    }

    private static void Take(IndexProtocol.Drive[] drives)
    {
        FolderSizes.Shared.Quick = drives.Any(d => d.Ready) ? Sizes : null;
        if (drives.SequenceEqual(_drives)) return;
        _drives = drives;
        Changed?.Invoke();
    }

    // ---------------------------------------------------------------- asking
    private static async Task<IndexProtocol.Drive[]> Status(bool wait)
    {
        var body = await Ask(new(IndexProtocol.Ask.Status, Wait: wait), wait ? Ready : Answering, default).ConfigureAwait(false);
        if (body == null) return null;
        var drives = IndexProtocol.ReadStatus(body);
        Outdated = drives == null;
        return drives;
    }

    /// <summary>The files on a drive that fit, or null when it does not answer.</summary>
    public static async Task<List<FileHit>> Search(string root, string[] words, int most, CancellationToken stop)
    {
        var fit = words.Take(IndexProtocol.MostWords).Where(w => w.Length <= IndexProtocol.LongestWord).ToArray();
        if (fit.Length == 0) return null;
        var body = await Ask(new(IndexProtocol.Ask.Search, Drive: root, Words: fit, Most: Math.Min(most, IndexProtocol.MostHits)), Answering, stop).ConfigureAwait(false);
        try { return body == null ? null : IndexProtocol.ReadHits(body); } catch (InvalidDataException) { return null; }
    }

    private static async Task<IReadOnlyList<FolderSizes.Total?>> Sizes(IReadOnlyList<string> folders, CancellationToken stop)
    {
        var all = new List<FolderSizes.Total?>(folders.Count);
        foreach (var some in folders.Chunk(1000))
        {
            var body = await Ask(new(IndexProtocol.Ask.Sizes, Folders: some), Answering, stop).ConfigureAwait(false);
            if (body == null) return null;
            try { all.AddRange(IndexProtocol.ReadSizes(body).Select(s => s is { } n ? new FolderSizes.Total(n.Bytes, n.Online, n.Partial) : (FolderSizes.Total?)null)); }
            catch (InvalidDataException) { return null; }
        }
        return all.Count == folders.Count ? all : null;
    }

    /// <summary>One question, one answer. Null when there is none.</summary>
    private static async Task<byte[]> Ask(IndexProtocol.Question question, TimeSpan longest, CancellationToken stop)
    {
        using var late = CancellationTokenSource.CreateLinkedTokenSource(stop);
        late.CancelAfter(longest);
        try
        {
            // It may find out what this user is allowed to see, and nothing more.
            await using var pipe = new NamedPipeClientStream(".", IndexProtocol.Pipe, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Impersonation);
            await pipe.ConnectAsync(Connecting, late.Token).ConfigureAwait(false);
            await pipe.WriteAsync(IndexProtocol.Write(question), late.Token).ConfigureAwait(false);
            return await IndexProtocol.Receive(pipe, IndexProtocol.LongestAnswer, late.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            // Not there any more: back to PearUI's own ways, until it is looked for again.
            if (!stop.IsCancellationRequested && question.Ask != IndexProtocol.Ask.Status) Take(Array.Empty<IndexProtocol.Drive>());
            return null;
        }
    }

    // ---------------------------------------------------------------- on and off
    /// <summary>Windows asks for an administrator's yes. False: it was not given, or it did not work.</summary>
    public static async Task<bool> Switch(bool on)
    {
        string user = WindowsIdentity.GetCurrent().User?.Value;
        if (!Available || user == null) return false;
        bool done = await Task.Run(() =>
        {
            try
            {
                using var p = Process.Start(new ProcessStartInfo(Program, on ? "install " + user : "uninstall") { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden });
                if (p == null) return false;
                p.WaitForExit();
                if (p.ExitCode != 0) ErrorLog.Note(new Win32Exception(p.ExitCode));
                return p.ExitCode == 0;
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223 /* no was said */) { return false; }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException) { ErrorLog.Note(ex); return false; }
        });
        if (done) await Task.Delay(500);   // the service has only just been started
        Look();
        return done;
    }
}

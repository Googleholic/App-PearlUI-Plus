using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Principal;
using PearUI.Launcher;

namespace PearUI.Index;

/// <summary>Being a Windows service, and becoming one.</summary>
internal static unsafe class Service
{
    private const string Shown = "PearlUI+ drive index";
    private const string About = "Lets PearlUI+ find files by name and show folder sizes at once. Switched on and off in PearlUI+ under Settings, Search. Reads names and sizes only, keeps them in memory, and sends nothing anywhere.";
    /// <summary>Only administrators can write there, so nobody else can change what runs with these rights.</summary>
    private static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "PearlUI+ Drive Index");
    private static readonly string Exe = Path.Combine(Folder, "PearIndex.exe");

    // ---------------------------------------------------------------- running
    private static readonly CancellationTokenSource Stop = new();
    private static SecurityIdentifier _user;
    private static nint _handle;

    public static int Run(SecurityIdentifier user)
    {
        _user = user;
        fixed (char* name = IndexProtocol.Service)
        {
            var table = stackalloc nint[4] { (nint)name, (nint)(delegate* unmanaged<uint, nint, void>)&Begin, 0, 0 };
            return StartServiceCtrlDispatcherW(table) ? 0 : Marshal.GetLastPInvokeError();
        }
    }

    [UnmanagedCallersOnly]
    private static void Begin(uint count, nint args)
    {
        _handle = RegisterServiceCtrlHandlerExW(IndexProtocol.Service, &Control, 0);
        Say(4 /* running */);
        uint error = 0;
        try { new Server(_user, Stop.Token).Run().Wait(); }
        catch (Exception ex) when (ex.GetBaseException() is OperationCanceledException) { }
        catch (Exception) { error = 1; }
        Say(1 /* stopped */, Stop.IsCancellationRequested ? 0 : Math.Max(error, 1));
    }

    [UnmanagedCallersOnly]
    private static uint Control(uint what, uint type, nint data, nint context)
    {
        if (what is 1 or 5) { Say(3 /* stopping */); Stop.Cancel(); }   // stop, shutdown
        return what is 1 or 4 or 5 ? 0u : 120;
    }

    private static void Say(uint state, uint error = 0)
    {
        var s = stackalloc uint[7] { 0x10, state, state == 4 ? 5u : 0, error, 0, 0, state == 3 ? 5000u : 0 };
        SetServiceStatus(_handle, s);
    }

    // ---------------------------------------------------------------- on and off
    public static void Install(SecurityIdentifier user)
    {
        Uninstall();
        Directory.CreateDirectory(Folder);
        File.Copy(Environment.ProcessPath!, Exe, true);

        nint all = Check(OpenSCManagerW(null, null, 2 /* create */)), s = 0;
        try
        {
            s = Check(CreateServiceW(all, IndexProtocol.Service, Shown, 0xF01FF, 0x10, 2 /* automatic */, 1, $"\"{Exe}\" run {user.Value}", null, 0, null, null, null));
            fixed (char* about = About)
            {
                nint text = (nint)about;
                Check(ChangeServiceConfig2W(s, 1, &text));
            }
            // Of all that Windows itself may do, only what reading a drive and answering as somebody else takes.
            fixed (char* rights = "SeChangeNotifyPrivilege\0SeManageVolumePrivilege\0SeImpersonatePrivilege\0")
            {
                nint list = (nint)rights;
                Check(ChangeServiceConfig2W(s, 6, &list));
            }
            // After a crash: again in a minute, twice; then not until the next start.
            var actions = stackalloc uint[6] { 1, 60_000, 1, 60_000, 0, 0 };
            var failure = stackalloc nint[5] { 86_400, 0, 0, 3, (nint)actions };
            Check(ChangeServiceConfig2W(s, 2, failure));
            uint late = 1;   // starting Windows comes first
            Check(ChangeServiceConfig2W(s, 3, &late));
            Check(StartServiceW(s, 0, 0));
        }
        catch
        {
            if (s != 0) DeleteService(s);
            throw;
        }
        finally { if (s != 0) CloseServiceHandle(s); CloseServiceHandle(all); }
    }

    public static void Uninstall()
    {
        nint all = Check(OpenSCManagerW(null, null, 1));
        try
        {
            nint s = OpenServiceW(all, IndexProtocol.Service, 0x10000 | 0x20 | 0x4 /* delete, stop, ask */);
            if (s == 0)
            {
                if (Marshal.GetLastPInvokeError() != 1060 /* there is none */) throw new Win32Exception(Marshal.GetLastPInvokeError());
            }
            else
            {
                try
                {
                    var status = stackalloc uint[7];
                    ControlService(s, 1, status);
                    for (int i = 0; i < 100 && QueryServiceStatus(s, status) && status[1] != 1; i++) Thread.Sleep(100);
                    if (!DeleteService(s) && Marshal.GetLastPInvokeError() != 1072 /* already being deleted */) throw new Win32Exception(Marshal.GetLastPInvokeError());
                }
                finally { CloseServiceHandle(s); }
            }
        }
        finally { CloseServiceHandle(all); }
        // Its own two things, nothing else.
        for (int i = 0; File.Exists(Exe); i++)
            try { File.Delete(Exe); } catch (Exception ex) when (i < 30 && ex is IOException or UnauthorizedAccessException) { Thread.Sleep(100); }
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder); } catch (IOException) { }
    }

    private static nint Check(nint handle) => handle != 0 ? handle : throw new Win32Exception(Marshal.GetLastPInvokeError());
    private static void Check(bool done) { if (!done) throw new Win32Exception(Marshal.GetLastPInvokeError()); }

    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool StartServiceCtrlDispatcherW(nint* table);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)] private static extern nint RegisterServiceCtrlHandlerExW(string name, delegate* unmanaged<uint, uint, nint, nint, uint> handler, nint context);
    [DllImport("advapi32.dll")] private static extern bool SetServiceStatus(nint handle, uint* status);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenSCManagerW(string machine, string database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] private static extern nint OpenServiceW(nint all, string name, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CreateServiceW(nint all, string name, string shown, uint access, uint type, uint start, uint error, string command, string group, nint tag, string needs, string account, string password);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool ChangeServiceConfig2W(nint service, uint what, void* value);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool StartServiceW(nint service, uint count, nint args);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool ControlService(nint service, uint what, uint* status);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool QueryServiceStatus(nint service, uint* status);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DeleteService(nint service);
    [DllImport("advapi32.dll")] private static extern bool CloseServiceHandle(nint handle);
}

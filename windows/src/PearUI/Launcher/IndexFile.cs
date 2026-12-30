using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace PearUI.Launcher;

/// <summary>
/// Where the index of a drive is kept between two starts: one file for each, in the user's own folder, with nothing in it but names, days and
/// what is in which folder. Plain C# so the tests can link it.
/// </summary>
internal sealed class IndexFile
{
    /// <summary>Goes up when <see cref="FileNoise"/> leaves out other folders than before: an index made by the old rules is not used.</summary>
    private const int Rules = 1;

    private readonly string _root, _path, _leaveAlone;
    private readonly object _gate = new();
    private bool _dropped;

    public IndexFile(string folder, string root, IEnumerable<string> leaveAlone)
    {
        _root = root;
        _path = Path.Combine(folder, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root.TrimEnd('\\').ToUpperInvariant())))[..16] + ".names");
        _leaveAlone = string.Join('|', leaveAlone.Order(StringComparer.OrdinalIgnoreCase)).ToUpperInvariant();
    }

    public string Name => _path;

    /// <summary>The same letter can be another drive the next time.</summary>
    private string About()
    {
        uint serial = GetVolumeInformationW(Path.GetPathRoot(_root) is { Length: > 0 } r ? (r.EndsWith('\\') ? r : r + "\\") : _root, null, 0, out uint n, out _, out _, null, 0) ? n : 0;
        return $"{Rules}|{serial:X8}|{_root}|{_leaveAlone}";
    }

    public FileIndexStore Load()
    {
        try
        {
            using var file = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
            return FileIndexStore.Load(file, About(), _root);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public bool Save(FileIndexStore store)
    {
        string temp = _path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var file = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20)) store.Save(file, About());
            lock (_gate)
            {
                if (!_dropped) { File.Move(temp, _path, overwrite: true); return true; }
                File.Delete(temp);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }   // without it, the next start goes through the drive first, as ever
        return false;
    }

    /// <summary>The place is not searched any more: its names are not left lying about.</summary>
    public void Drop()
    {
        lock (_gate)
        {
            _dropped = true;
            foreach (string f in new[] { _path, _path + ".tmp" }) try { File.Delete(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetVolumeInformationW(string root, char[] label, int labelSize, out uint serial, out uint longest, out uint flags, char[] format, int formatSize);
}

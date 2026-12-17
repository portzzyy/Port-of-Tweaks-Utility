using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Tweaker.Apply;

/// <summary>
/// Deletes exactly the file (or empty folder) that was named. Another account can swap a folder for a junction between
/// listing and deleting, which would send an administrator's delete somewhere else. So the item is opened first, Windows
/// is asked where that handle really points, and only that handle is deleted.
/// </summary>
public static class ExactDelete
{
    private const uint Delete = 0x10000, ReadAttributes = 0x80, ShareAll = 7, OpenExisting = 3;
    private const uint OpenTheLinkItself = 0x00200000, BackupSemantics = 0x02000000; // the second also opens folders
    private const int DispositionInfoEx = 21;
    private const uint DispositionDelete = 0x1, IgnoreReadOnly = 0x10;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, [Out] char[] path, uint length, uint flags);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetFileInformationByHandle(SafeFileHandle file, int infoClass, ref uint flags, int size);

    /// <summary>False when it can't be opened, is in use, or isn't really at <paramref name="path"/>.</summary>
    public static bool TryDelete(string path)
    {
        var expected = Path.GetFullPath(path);
        using var h = CreateFileW(@"\\?\" + expected, Delete | ReadAttributes, ShareAll, IntPtr.Zero, OpenExisting,
            OpenTheLinkItself | BackupSemantics, IntPtr.Zero);
        if (h.IsInvalid) return false;
        var buffer = new char[32768];
        var length = GetFinalPathNameByHandleW(h, buffer, (uint)buffer.Length, 0);
        if (length == 0 || length >= buffer.Length) return false;
        if (!new string(buffer, 0, (int)length).Equals(@"\\?\" + expected, StringComparison.OrdinalIgnoreCase)) return false;
        var flags = DispositionDelete | IgnoreReadOnly;
        return SetFileInformationByHandle(h, DispositionInfoEx, ref flags, sizeof(uint));
    }
}

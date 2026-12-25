using System.Runtime.InteropServices;
using System.Text;

namespace Snapario.Services;

/// <summary>The name of the person signed in to Windows, as they write it.</summary>
static class Account
{
    /// <summary>Null when Windows has none. It may ask the network of a workplace, which takes time.</summary>
    public static string? FullName()
    {
        const int nameDisplay = 3;
        var name = new StringBuilder(256);
        var size = (uint)name.Capacity;
        if (GetUserNameExW(nameDisplay, name, ref size) && name.ToString().Trim() is { Length: > 0 } display) return display;
        // An account of this PC alone has it in the PC's own list instead.
        if (NetUserGetInfo(null, Environment.UserName, 10, out var found) != 0) return null;
        try { return Marshal.PtrToStructure<UserInfo>(found).FullName?.Trim() is { Length: > 0 } full ? full : null; }
        finally { NetApiBufferFree(found); }
    }

    /// <summary>USER_INFO_10.</summary>
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct UserInfo
    {
        public string? Name, Comment, UserComment, FullName;
    }

    [DllImport("secur32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.U1)]
    static extern bool GetUserNameExW(int format, StringBuilder name, ref uint size);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    static extern int NetUserGetInfo(string? server, string user, int level, out IntPtr info);

    [DllImport("netapi32.dll")] static extern int NetApiBufferFree(IntPtr buffer);
}

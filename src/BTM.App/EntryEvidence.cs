using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace BTM.App;

// Only the OS-designated link-name field may be examined. Do not inspect window titles,
// shell history, documents, URI contents or the command line of a different app.
internal static class EntryEvidence
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Info
    {
        internal uint Size;
        internal nint Reserved, Desktop, Link;
        internal uint X, Y, Width, Height, CharsX, CharsY, Fill, Flags;
        internal ushort Show, Size2;
        internal nint Reserved2, Input, Output, Error;
    }
    [DllImport("kernel32.dll", EntryPoint = "GetStartupInfoW")]
    private static extern void Startup(out Info info);
    [DllImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int Query(uint flags, uint kind, string association, string verb, StringBuilder exe, ref uint length);

    internal static string Origin()
    {
        try
        {
            Startup(out var info);
            if ((info.Flags & 0x800) == 0 || info.Link == 0 || Marshal.PtrToStringUni(info.Link) is not string path ||
                !Path.IsPathFullyQualified(path) || !path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return "other";
            bool In(string folder) => folder.Length > 0 && path.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase);
            if (In(System.Environment.GetFolderPath(System.Environment.SpecialFolder.DesktopDirectory))) return "desktop";
            if (In(System.Environment.GetFolderPath(System.Environment.SpecialFolder.Programs))) return "start";
            if (In(Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.ApplicationData), @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar"))) return "taskbar";
            return "link";
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return "other"; }
    }
    internal static bool Handler(string kind, IEnumerable<string> files)
    {
        if (!Regex.IsMatch(kind, @"\A(?:\.[a-zA-Z0-9]{1,15}|[a-zA-Z][a-zA-Z0-9+.-]{1,30})\z"))
            throw new InvalidOperationException("只输入扩展名（如 .mp4）或协议名（如 https），不要输入地址或文件路径。");
        uint len = 2048;
        var path = new StringBuilder((int)len);
        // ASSOCF_IS_PROTOCOL / ASSOCSTR_EXECUTABLE. An association is not evidence of a specific invocation.
        int result = Query(kind.StartsWith('.') ? 0u : 0x1000u, 2, kind, "open", path, ref len);
        return result == 0 && files.Contains(path.ToString(), StringComparer.OrdinalIgnoreCase);
    }
}

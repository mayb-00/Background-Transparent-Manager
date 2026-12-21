using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Win32.SafeHandles;

namespace BTM.App;

internal static class WindowsApi
{
    // Authorize no operations. Verify the embedded Authenticode signature offline, without UI.
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustFile { public uint Size; public IntPtr Path, Handle, Subject; }
    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public uint Size;
        public IntPtr Policy, Client;
        public uint UI, Revocation, Choice;
        public IntPtr File;
        public uint Action;
        public IntPtr State, Url;
        public uint Flags, Context;
        public IntPtr Settings;
    }
    [DllImport("wintrust.dll", ExactSpelling = true)]
    private static extern int WinVerifyTrust(IntPtr window, ref Guid action, ref TrustData data);

    [DllImport("wintrust.dll")]
    private static extern IntPtr WTHelperProvDataFromStateData(IntPtr state);
    [DllImport("wintrust.dll")]
    private static extern IntPtr WTHelperGetProvSignerFromChain(IntPtr data, uint index, bool counterSigner, uint counterIndex);
    [DllImport("wintrust.dll")]
    private static extern IntPtr WTHelperGetProvCertFromChain(IntPtr signer, uint index);
    [StructLayout(LayoutKind.Sequential)]
    private struct CertHeader { public uint Size; public IntPtr CertContext; }

    public static bool SignedBy(string file, string signer) => VerifiedSigner(file) is { Length: > 0 } actual &&
        actual.Equals(signer, StringComparison.OrdinalIgnoreCase);

    internal static string? VerifiedSigner(string file)
    {
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE");
        var info = new TrustFile { Size = (uint)Marshal.SizeOf<TrustFile>(), Path = Marshal.StringToCoTaskMemUni(file) };
        var trust = new TrustData
        {
            Size = (uint)Marshal.SizeOf<TrustData>(),
            UI = 2,
            Choice = 1,
            Flags = 0x1000,
            Action = 1,
            File = Marshal.AllocHGlobal(Marshal.SizeOf<TrustFile>())
        };
        try
        {
            Marshal.StructureToPtr(info, trust.File, false);
            if (WinVerifyTrust(new IntPtr(-1), ref action, ref trust) != 0) return null;
            // Read the certificate that WinTrust actually verified, including for dual-signed files.
            var data = WTHelperProvDataFromStateData(trust.State);
            if (data == IntPtr.Zero) return null;
            var chain = WTHelperGetProvSignerFromChain(data, 0, false, 0);
            if (chain == IntPtr.Zero) return null;
            var leaf = WTHelperGetProvCertFromChain(chain, 0);
            if (leaf == IntPtr.Zero) return null;
            var context = Marshal.PtrToStructure<CertHeader>(leaf).CertContext;
            if (context == IntPtr.Zero) return null;
            using var cert = new X509Certificate2(context);
            return cert.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (CryptographicException) { return null; }
        finally
        {
            trust.Action = 2;
            if (trust.State != IntPtr.Zero) WinVerifyTrust(new IntPtr(-1), ref action, ref trust);
            Marshal.FreeHGlobal(trust.File);
            Marshal.FreeCoTaskMem(info.Path);
        }
    }

    private sealed class ScHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public ScHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseServiceHandle(handle);
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern ScHandle OpenSCManager(string? machine, string? database, uint access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern ScHandle OpenService(ScHandle manager, string name, uint access);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32.dll")]
    private static extern bool QueryServiceStatus(ScHandle service, [Out] uint[] status);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ChangeServiceConfig(ScHandle service, uint type, uint start, uint error,
        IntPtr path, IntPtr group, IntPtr tag, IntPtr dependencies, IntPtr account, IntPtr password, IntPtr display);

    internal static void SetAutomatic(string name, bool automatic, Action recheck)
    {
        using var manager = OpenSCManager(null, null, 1);
        if (manager.IsInvalid) throw new UnauthorizedAccessException("无法连接服务管理器");
        using var service = OpenService(manager, name, 2); // SERVICE_CHANGE_CONFIG only
        if (service.IsInvalid) throw new UnauthorizedAccessException("无法修改指定服务");
        recheck();
        const uint unchanged = uint.MaxValue;
        if (!ChangeServiceConfig(service, unchanged, automatic ? 2u : 3u, unchanged, 0, 0, 0, 0, 0, 0, 0))
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
    }
    public static bool? ServiceRunning(string name)
    {
        using var manager = OpenSCManager(null, null, 1); // SC_MANAGER_CONNECT
        if (manager.IsInvalid) return null;
        using var service = OpenService(manager, name, 4); // SERVICE_QUERY_STATUS
        uint[] status = new uint[7];
        if (service.IsInvalid || !QueryServiceStatus(service, status)) return null;
        return status[1] switch { 1 => false, 4 => true, _ => null };
    }
}

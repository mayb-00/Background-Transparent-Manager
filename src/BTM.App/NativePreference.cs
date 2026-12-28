using BTM.Core;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BTM.App;

internal static class NativePreference
{
    // Trusted build input, never a runtime path from a CLI argument or a discovered installation.
    private sealed record Card(string Name, string Scope, string Route, string Root, string Image,
        string Version, string Publisher, string Digest, string Config, string Key, int Confirm, int Direct);

    private static Card? Load()
    {
        try
        {
            using var stream = typeof(NativePreference).Assembly.GetManifestResourceStream("BTM.Close.card");
            if (stream == null || stream.Length > 4096) return null;
            return JsonSerializer.Deserialize<Card>(stream, new JsonSerializerOptions
            {
                RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
                UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false
            });
        }
        catch (JsonException) { return null; }
    }

    private static readonly Card? Profile = Load();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint GetFinalPathNameByHandleW(SafeFileHandle file, StringBuilder path, uint size, uint flags);

    [StructLayout(LayoutKind.Sequential)]
    private struct FileInfoNative
    {
        public uint Attributes;
        public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
        public uint Volume, High, Low, Links, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoNative info);

    private static FileStream Open(Card card, string relative, int max)
    {
        string root = card.Root;
        if (!Path.IsPathFullyQualified(root) || !char.IsAsciiLetter(root[0]) || root[1..3] != @":\" ||
            new DriveInfo(root[..3]).DriveType != DriveType.Fixed || Path.GetFullPath(root) != root ||
            relative.Split('\\').Any(part => part is "" or "." or ".." || part.EndsWith('.') ||
                part.EndsWith(' ') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) throw new IOException();
        string path = Path.Combine(root, relative);
        for (string? current = path; current != null; current = Path.GetDirectoryName(current))
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            var final = new StringBuilder(1024);
            uint length = GetFinalPathNameByHandleW(file.SafeFileHandle, final, 1024, 0);
            if (length is 0 or >= 1024 || !string.Equals(final.ToString(), @"\\?\" + path, StringComparison.Ordinal) ||
                !GetFileInformationByHandle(file.SafeFileHandle, out var info) || info.Links != 1 ||
                file.Length < 1 || file.Length > max) throw new IOException();
            return file;
        }
        catch { file.Dispose(); throw; }
    }

    private static CloseMode Read(Card card)
    {
        try
        {
            using var image = Open(card, card.Image, 1 << 30);
            if (Convert.ToHexString(SHA256.HashData(image)) != card.Digest ||
                FileVersionInfo.GetVersionInfo(image.Name).FileVersion != card.Version ||
                !WindowsApi.SignedBy(image.Name, card.Publisher)) return CloseMode.Unknown;
            using var config = Open(card, card.Config, SavedClose.MaxBytes);
            byte[] bytes = new byte[checked((int)config.Length)];
            try
            {
                config.ReadExactly(bytes);
                return SavedClose.Decode(bytes, card.Key, card.Confirm, card.Direct);
            }
            finally { CryptographicOperations.ZeroMemory(bytes); }
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return CloseMode.Unknown; }
    }

    internal static int Report()
    {
        var mode = Profile is { } card ? Read(card) : CloseMode.Unknown;
        Console.WriteLine(JsonSerializer.Serialize(new { Mode = mode.ToString(), ActionAuthorized = false }));
        return mode == CloseMode.Unknown ? 1 : 0;
    }

    internal static void AddTo(FlowLayoutPanel commands)
    {
        if (Profile is not { } card) return;
        var button = new Button { Text = card.Name + " · 读取关闭设置…", AutoSize = true };
        commands.Controls.Add(button);
        button.Click += async (_, _) =>
        {
            button.Enabled = false;
            try
            {
                var mode = await Task.Run(() => Read(card));
                if (button.IsDisposed || button.FindForm() is not { Visible: true } owner) return;
                string value = mode switch
                {
                    CloseMode.Confirm => "弹窗确认",
                    CloseMode.Direct => "直接退出",
                    _ => "未确认。请在原应用核对版本和设置。"
                };
                MessageBox.Show(owner, $"{card.Scope} · 已保存的关闭设置：{value}\n\n适配版本 {card.Version}\n原应用路径：{card.Route}\n\n只读，不代表运行中的临时选择。未启动或修改应用。",
                    card.Name + " · 原生设置", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally { if (!button.IsDisposed) button.Enabled = true; }
        };
    }
}

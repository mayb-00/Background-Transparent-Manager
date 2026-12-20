using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace BTM.App;

[SupportedOSPlatform("windows")]
internal static class ShellShortcut
{
    internal static void WriteVerified(string path, string target, string arguments)
    {
        object? shell = null, link = null, check = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", throwOnError: true)!)!;
            link = ((dynamic)shell).CreateShortcut(path);
            string working = Path.GetDirectoryName(target)!;
            // Legacy shortcut automation can round-trip Description through the
            // local code page. The receipt marker must survive any Windows locale.
            string description = "BTM managed launch " + Guid.NewGuid().ToString("N");
            ((dynamic)link).TargetPath = target;
            ((dynamic)link).Arguments = arguments;
            ((dynamic)link).WorkingDirectory = working;
            ((dynamic)link).Description = description;
            ((dynamic)link).IconLocation = target + ",0";
            ((dynamic)link).Save();
            check = ((dynamic)shell).CreateShortcut(path);
            List<string> mismatches = [];
            if (!string.Equals((string)((dynamic)check).TargetPath, target, StringComparison.OrdinalIgnoreCase))
                mismatches.Add("TargetPath");
            if ((string)((dynamic)check).Arguments != arguments) mismatches.Add("Arguments");
            if (!string.Equals((string)((dynamic)check).WorkingDirectory, working, StringComparison.OrdinalIgnoreCase))
                mismatches.Add("WorkingDirectory");
            if ((string)((dynamic)check).Description != description) mismatches.Add("Description");
            if (mismatches.Count != 0)
                throw new InvalidDataException("快捷方式回读与预期不符，未发布：" + string.Join(", ", mismatches));
        }
        finally
        {
            // A COM runtime wrapper can be shared by multiple acquisitions.
            foreach (var item in new[] { check, link, shell })
                if (item != null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
        }
    }
}

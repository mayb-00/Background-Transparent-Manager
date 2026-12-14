using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BTM.Core;

namespace BTM.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        var example = args.Contains("--example");
        if (args is ["--manage"])
        {
            ApplicationConfiguration.Initialize();
            return ManagementDialog.Confirm();
        }
        if (args.Contains("--report"))
        {
            using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            try
            {
                var options = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
                output.WriteLine(JsonSerializer.Serialize(Load(example), options));
                return 0;
            }
            catch (Exception ex) { output.WriteLine(JsonSerializer.Serialize(new { error = ex.Message })); return 1; }
        }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(example));
        return 0;
    }

    internal static AppSnapshot Load(bool example)
    {
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException("请使用 Windows 64 位环境");
        if (!example && LabProfile.Current is { } profile) return new WindowsInventory(profile.Rule).Scan();
        var path = Path.Combine(AppContext.BaseDirectory, example ? "samples/example.json" : "rules/app.json");
        if (!File.Exists(path)) throw new FileNotFoundException("找不到本地规则，请检查程序目录中的规则文件。");
        if (new FileInfo(path).Length > 65536) throw new InvalidDataException("规则文件过大，未执行扫描。");
        var rule = Rule.Parse(File.ReadAllText(path));
        if (!example) return new WindowsInventory(rule).Scan();
        return new(DateTimeOffset.Now, rule.DisplayName, new(Installation.Verified, @"C:\Example\Player", "1.0", "虚构数据"), false,
            [new("登录启动",rule.Run.Value,"登录启动项",Startup.Missing,"未配置"),
             new("计划任务",rule.Task.Path,"后台任务",Startup.Enabled,"登录时、每小时重复"),
             new("系统服务","ExampleCache","缓存服务",Startup.Enabled,"随系统自动启动",true),
             new("系统服务","ExampleRepair","修复服务",Startup.Manual,"按需启动",false)],
            [new(42, "helper.exe", Role.Background, "后台组件", @"C:\Example\Player\helper.exe")], [], true);
    }
}

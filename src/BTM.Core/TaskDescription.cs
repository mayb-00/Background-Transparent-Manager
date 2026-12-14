using System.Xml;
using System.Xml.Linq;

namespace BTM.Core;

public record TaskDescription(Startup Status, string Reason)
{
    public static TaskDescription Read(string xml, bool enabled, string path, string args)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 1024 * 1024
        });
        var root = XElement.Load(reader);
        var ns = root.Name.Namespace;
        var actions = root.Element(ns + "Actions")?.Elements().ToArray() ?? [];
        if (actions.Length != 1 || actions[0].Name != ns + "Exec"
            || !string.Equals(actions[0].Element(ns + "Command")?.Value.Trim().Trim('"'), path, StringComparison.OrdinalIgnoreCase)
            || (actions[0].Element(ns + "Arguments")?.Value.Trim() ?? "") != args)
            return new(Startup.Mismatch, "任务动作与规则不符，未计入应用");
        if (!enabled) return new(Startup.Disabled, "任务已禁用");
        var descriptions = new List<string>();
        foreach (var trigger in root.Element(ns + "Triggers")?.Elements() ?? [])
        {
            if ((bool?)trigger.Element(ns + "Enabled") == false) continue;
            var type = trigger.Name.LocalName switch
            {
                "LogonTrigger" => "登录时",
                "BootTrigger" => "开机时",
                "CalendarTrigger" => "日历计划",
                "TimeTrigger" => "定时",
                "EventTrigger" => "事件触发",
                "IdleTrigger" => "空闲时",
                "SessionStateChangeTrigger" => "会话状态变化",
                "RegistrationTrigger" => "注册时",
                _ => null
            };
            if (type is null) return new(Startup.Unknown, "存在未识别的触发器");
            var interval = trigger.Element(ns + "Repetition")?.Element(ns + "Interval")?.Value;
            descriptions.Add(type + (interval switch { null => "", "PT1H" => "（每小时重复）", _ => $"（间隔 {interval}）" }));
        }
        return descriptions.Count == 0 ? new(Startup.Manual, "没有启用的自动触发器")
            : new(Startup.Enabled, string.Join("、", descriptions.Distinct()));
    }
}

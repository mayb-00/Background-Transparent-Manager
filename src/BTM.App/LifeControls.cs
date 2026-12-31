using Microsoft.Win32;
using BTM.Core;

namespace BTM.App;

internal sealed partial class LifeDesk
{
    private readonly ReturnBrake[] brakes = apps.Select(_ => new ReturnBrake()).ToArray();
    private readonly bool[] unavailable = new bool[apps.Length];
    private const string Pauses = @"Software\BTM\LifeDesk\Paused";

    // Absence means observe; a pause is never an authorization to change an application.
    private static bool ReadPause(string id)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Pauses);
        if (key == null || !key.GetValueNames().Contains(id, StringComparer.OrdinalIgnoreCase)) return false;
        if (key.GetValueKind(id) != RegistryValueKind.DWord || key.GetValue(id) is not 1)
            throw new InvalidDataException();
        return true;
    }

    private void LoadPause(int i)
    {
        try { paused[i] = ReadPause(apps[i].Id); unavailable[i] = false; }
        catch (Exception e) when (e is not OutOfMemoryException) { unavailable[i] = paused[i] = true; }
        if (paused[i]) view.Apps.Items[i].SubItems[1].Text = "—";
    }

    private void ChangePause(int i)
    {
        string id = apps[i].Id;
        try
        {
            if (unavailable[i] || ReadPause(id) != paused[i]) throw new InvalidDataException();
            using var key = Registry.CurrentUser.CreateSubKey(Pauses);
            if (paused[i]) key.DeleteValue(id);
            else key.SetValue(id, 1, RegistryValueKind.DWord);
            if (ReadPause(id) == paused[i]) throw new IOException();
            paused[i] = !paused[i];
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            unavailable[i] = paused[i] = true;
            MessageBox.Show(view, "暂停记录冲突或无法核实。本次已暂停该项，重开后请重新核对。", "见微");
        }
        brakes[i].Observe(Environment.TickCount64, null, true);
    }

    private void Controls(LifeTray tray)
    {
        view.Quit.Click += (_, _) => tray.Quit();
        view.ResumeChecks.Click += (_, _) =>
        {
            int i = Selected;
            if (i < 0 || busy || !brakes[i].Locked) return;
            if (MessageBox.Show(view, $"重置{apps[i].Name}本次整组重现计数？不会清除观察历史或关闭当前实例。", "解除本次重开保护",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            brakes[i].Reset();
            Show();
        };
        view.OwnLogin.Click += (_, _) =>
        {
            try
            {
                bool was = NativeWatchLogin.LifeRegistered();
                string question = was ? "撤销见微多软件后台的登录登记？" : "登录 Windows 时在托盘启动见微多软件后台？";
                if (MessageBox.Show(view, question + "\r\n只修改本用户的见微登记，不改目标应用或系统审批。登记不等于实际启动。",
                        "见微登录启动", MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                        MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
                NativeWatchLogin.ChangeLife(!was);
                if (NativeWatchLogin.LifeRegistered() == was) throw new IOException();
                view.Status.Text = was ? "已撤销见微登录登记。" : "见微登录登记已回读；实际登录启动尚未核实。";
                MessageBox.Show(view, view.Status.Text, "见微");
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                MessageBox.Show(view, "无法确认见微登录登记。仅支持固定目录的独立发布版；请核对同名冲突和 Windows 启动审批。", "见微");
            }
        };
    }
}

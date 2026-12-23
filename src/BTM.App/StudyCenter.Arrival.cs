using BTM.Core;
using System.Diagnostics;

namespace BTM.App;

internal sealed partial class StudyCenter
{
    private readonly System.Windows.Forms.Timer quick = new() { Interval = ArrivalHint.IntervalMs };
    private readonly Stopwatch watchAge = new();
    private Target? watched;
    private ActivationTrack? track;
    private ObservedExit? pin;
    private bool probing;
    private int revision;

    private bool Eligible(Target target) => !demo && !IsDisposed && !Disposing && paused == null && guard == null &&
        target.Card != null && (target == followOnce || target.Arrival != null) && Checked is [var only] && target == only;

    private void EndWatch()
    {
        revision++;
        quick.Stop(); watchAge.Reset();
        track?.Stop(); track = null; watched = null;
        DropPin();
    }
    private void DropPin()
    {
        var old = pin; pin = null; old?.Dispose();
    }
    private void WatchPoint(Target target, StudyPoint point)
    {
        if (!Eligible(target) || target.Card is not { } card) { EndWatch(); return; }
        if (watched != target || track == null)
        {
            EndWatch(); watched = target; track = new(card.Version); watchAge.Restart();
        }
        if (track.Change == ActivationChange.Interrupted) return;
        revision++;
        var change = track.Observe(point, watchAge.Elapsed);
        if (change != ActivationChange.None)
        {
            string text = change switch
            {
                ActivationChange.Idle => "已建立无主程序基线，短时加快出现核对",
                ActivationChange.Existing => "跟随前主程序已在运行，本次不推断启动时间",
                ActivationChange.WithBackground => "已有组件时出现主程序，保留原有组件",
                ActivationChange.Appeared => "已核对新主程序，具体打开方式未知",
                ActivationChange.MainGone => "主程序暂未见，短时核对是否重开",
                ActivationChange.Replaced => "主实例全部更换，可能是更新或重启",
                ActivationChange.Reopened => "主程序再次出现，不沿用旧退出判断",
                _ => "快速核对中断，回到普通只读抽样"
            };
            if (track.SampleDelay is { } delay) text += $" · 创建至采到约 {delay.TotalMilliseconds:F0} ms（非启动耗时）";
            target.Series.Note(point.At, text);
        }
        if (track.Armed(watchAge.Elapsed)) quick.Start(); else quick.Stop();
        var anchor = point.Processes.FirstOrDefault(p => p.Id == track.AnchorId);
        if (anchor == null) { DropPin(); return; }
        if (pin?.Matches(anchor) == true) return;
        DropPin();
        var paths = StudyInventory.Roots.Select(root => Path.Combine(root, card.Folder, card.Main));
        pin = ObservedExit.TryPin(anchor, paths, ExitHint);
    }
    private void ExitHint(ObservedExit source)
    {
        try
        {
            BeginInvoke((Action)(async () =>
            {
                if (source != pin || watched == null || !CanWake(watched)) return;
                watched.Series.Note(DateTimeOffset.Now, source.ReturnedZero() switch
                {
                    true => "已观察的主实例返回零，不代表用户主动退出或任务完成",
                    false => "已观察的主实例返回非零，原因未知；请核对更新、异常或重启",
                    _ => "收到主实例退出提示，返回状态未知"
                });
                if (track?.Request(watchAge.Elapsed, false, true) == WakeReason.InstanceExit) await Sample();
            }));
        }
        catch (InvalidOperationException) { /* the owner may already be closed */ }
    }
    private bool CanWake(Target target) => !busy && timer.Enabled && elapsed.Elapsed < TimeSpan.FromMinutes(30) && Eligible(target);
    private async Task ProbeName()
    {
        if (probing || busy) return;
        if (watched is not { Card: { } card } target || !CanWake(target) || track == null)
        { EndWatch(); return; }
        if (!track.Armed(watchAge.Elapsed)) { quick.Stop(); return; }
        if (!track.Waiting(watchAge.Elapsed)) return;
        int ticket = revision;
        probing = true;
        try
        {
            bool seen = await Task.Run(() => ArrivalHint.Present(card.Main));
            if (ticket != revision || IsDisposed || !CanWake(target) || track == null) return;
            if (track.Request(watchAge.Elapsed, seen, false) == WakeReason.NameHint) await Sample();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { if (!IsDisposed && ticket == revision) EndWatch(); }
        finally { probing = false; }
    }
}

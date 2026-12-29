namespace BTM.Core;

// One writer, inspected only after the operation. A receipt cannot dispatch anything.
public sealed class ResidualProgress
{
    private enum Step { Checking, Entered, Returned, Exited, Rejected }
    private Step step;
    private TaskCompletionSource? menuAttempt;
    public bool IsMenu => menuAttempt != null;
    public bool IsClose { get; private init; }
    public static ResidualProgress ForClose() => new() { IsClose = true };
    public Task? MenuAttempt => menuAttempt?.Task;
    public static ResidualProgress ForMenu() => new()
    {
        menuAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously)
    };
    public string Phase { get; set; } = "核对保护设置";
    public string? Followup { get; set; }

    public void EnterCall()
    {
        Move(Step.Checking, Step.Entered);
        menuAttempt?.TrySetResult();
    }
    public void Returned()
    {
        if (IsClose) throw new InvalidOperationException();
        Move(Step.Entered, Step.Returned);
    }
    public void Posted(bool accepted)
    {
        if (!IsClose) throw new InvalidOperationException();
        Move(Step.Entered, accepted ? Step.Returned : Step.Rejected);
    }
    public void ObservedExit()
    {
        if (IsMenu || IsClose) throw new InvalidOperationException();
        Move(Step.Returned, Step.Exited);
    }

    private void Move(Step from, Step to)
    {
        if (step != from) throw new InvalidOperationException();
        step = to;
    }

    public string Summary => IsClose ? CloseSummary : IsMenu ? MenuSummary : ResidualSummary;

    private string CloseSummary => step switch
    {
        Step.Checking => $"未发送关窗请求：{Phase}。",
        Step.Entered => "已尝试关窗，投递结果未知。请先核对原窗口，不要重复操作。",
        Step.Rejected => "系统未接受关窗请求。请先核对原窗口。",
        _ => "关窗请求已入队，不代表窗口已关闭或应用已退出。请查看原应用提示。"
    };

    private string MenuSummary => step switch
    {
        Step.Checking => $"未调用原生退出菜单：{Phase}。",
        Step.Entered => "已尝试调用退出菜单，调用结果未知。请查看原应用提示，不要重复操作。",
        _ => "退出菜单调用已返回，不代表应用已退出。请查看原应用提示，不要重复操作。"
    };

    private string ResidualSummary => step switch
    {
        Step.Checking => $"未发送结束请求：{Phase}。",
        Step.Entered => "已尝试结束，调用结果未确认。请勿重复操作。",
        Step.Returned => "结束调用已返回，原实例退出未确认。请勿重复操作。",
        _ => "已观察到原实例退出，不代表所有组件均已退出。"
    };

    public string Detail => Summary + "\n\n范围复查：" + (Followup ?? "没有完整回执，请先复查。");
}

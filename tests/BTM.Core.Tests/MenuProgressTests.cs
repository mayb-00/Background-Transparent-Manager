using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class MenuProgressTests
{
    [Fact]
    public async Task BlockedCallSignalsEntryButDoesNotCompleteTheWorker()
    {
        var receipt = ResidualProgress.ForMenu();
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempt = receipt.MenuAttempt!;
        Assert.False(attempt.IsCompleted);
        var worker = Task.Run(async () =>
        {
            receipt.EnterCall();
            await release.Task;
            receipt.Returned();
        });
        try
        {
            Assert.Same(attempt, await Task.WhenAny(worker, attempt).WaitAsync(TimeSpan.FromSeconds(5)));
            Assert.False(worker.IsCompleted);
        }
        finally { release.TrySetResult(); }
        await worker;
        Assert.Contains("调用已返回", receipt.Detail);
    }

    [Fact]
    public void CancelBeforeCallHasNoDispatchEvenIfGroupLaterDisappears()
    {
        var receipt = ResidualProgress.ForMenu();
        receipt.Phase = "已取消";
        Assert.False(receipt.MenuAttempt!.IsCompleted);
        Assert.Null(new ResidualProgress().MenuAttempt);
        receipt.Followup = "间隔复查均未见已知组件。";
        Assert.Contains("未调用原生退出菜单：已取消", receipt.Detail);
        Assert.DoesNotContain("结束请求", receipt.Detail);
        Assert.Throws<InvalidOperationException>(receipt.Returned);
    }

    [Fact]
    public void ThrowAfterEntryNeverBecomesNotCalledOrRetryable()
    {
        var receipt = ResidualProgress.ForMenu();
        int calls = 0;
        void Attempt()
        {
            receipt.EnterCall();
            calls++;
            throw new IOException();
        }
        Assert.Throws<IOException>(Attempt);
        receipt.Followup = "仍有实例。";
        Assert.Throws<InvalidOperationException>(Attempt);
        Assert.Equal(1, calls);
        Assert.Contains("调用结果未知", receipt.Detail);
        Assert.Contains("不要重复操作", receipt.Detail);
        Assert.DoesNotContain("未调用", receipt.Detail);
    }

    [Fact]
    public void ReturnedIsNotObservedExitEvenWithAnEmptySample()
    {
        var receipt = ResidualProgress.ForMenu();
        receipt.EnterCall();
        receipt.Returned();
        Assert.Throws<InvalidOperationException>(receipt.Returned);
        Assert.Throws<InvalidOperationException>(receipt.ObservedExit);
        Assert.Contains("没有完整回执", receipt.Detail);
        receipt.Followup = "间隔复查均未见已知组件。";
        Assert.Contains("调用已返回，不代表应用已退出", receipt.Detail);
        Assert.Contains(receipt.Followup, receipt.Detail);
    }
}

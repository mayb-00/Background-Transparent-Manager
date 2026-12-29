using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class WindowProgressTests
{
    [Fact]
    public void SameProcessOnAnotherThreadIsNotTheOriginalWindow()
    {
        var pin = new DeskPin(42, 1, "Demo", 123, 8);
        Assert.True(DeskApproval.SameWindowOwner(pin, 42, 8));
        Assert.False(DeskApproval.SameWindowOwner(pin, 42, 9));
        Assert.False(DeskApproval.SameWindowOwner(pin, 43, 8));
        Assert.False(DeskApproval.SameWindowOwner(pin with { Window = 0 }, 42, 8));
        Assert.False(DeskApproval.SameWindowOwner(pin with { WindowThread = 0 }, 42, 0));
    }

    [Theory]
    [InlineData(true, "已入队，不代表窗口已关闭或应用已退出")]
    [InlineData(false, "系统未接受关窗请求")]
    public void DeliveryAndFollowupAreIndependent(bool accepted, string expected)
    {
        var receipt = ResidualProgress.ForClose();
        Assert.Null(receipt.MenuAttempt);
        receipt.Phase = "已取消";
        Assert.Contains("未发送关窗请求：已取消", receipt.Detail);
        Assert.Throws<InvalidOperationException>(() => receipt.Posted(accepted));
        receipt.EnterCall();
        Assert.Contains("投递结果未知", receipt.Detail);
        Assert.Throws<InvalidOperationException>(receipt.Returned);
        receipt.Posted(accepted);
        receipt.Followup = "复查中断";
        Assert.Throws<InvalidOperationException>(receipt.EnterCall);
        Assert.Throws<InvalidOperationException>(receipt.ObservedExit);
        Assert.Throws<InvalidOperationException>(() => receipt.Posted(!accepted));
        Assert.Contains(expected, receipt.Detail);
        Assert.Contains("复查中断", receipt.Detail);
    }

    [Fact]
    public void MenuAndResidualDoNotAcceptWindowEvidence()
    {
        foreach (var r in new[] { new ResidualProgress(), ResidualProgress.ForMenu() })
        {
            r.EnterCall();
            Assert.Throws<InvalidOperationException>(() => r.Posted(true));
            r.Returned();
        }
    }
}

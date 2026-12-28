using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class ResidualProgressTests
{
    [Fact]
    public void OnlyOrderedEvidenceCanDescribeAnExit()
    {
        for (int prefix = 0; prefix <= 3; prefix++)
        {
            var result = new ResidualProgress { Phase = "已取消" };
            Action[] steps = [result.EnterCall, result.Returned, result.ObservedExit];
            foreach (var apply in steps.Take(prefix)) apply();
            var before = result.Summary;
            foreach (int i in Enumerable.Range(0, 3).Where(i => i != prefix))
            {
                Assert.Throws<InvalidOperationException>(steps[i]);
                Assert.Equal(before, result.Summary);
            }
            Assert.Contains(new[] { "已取消", "调用结果未确认", "原实例退出未确认", "已观察到原实例退出" }[prefix], before);
            Assert.Contains("没有完整回执", result.Detail);
            result.Followup = "仍有其他实例";
            Assert.Contains("仍有其他实例", result.Detail);
            Assert.Equal(before, result.Summary);
        }
    }
}

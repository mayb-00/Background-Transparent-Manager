using BTM.Core;
using Xunit;

namespace BTM.Core.Tests;

public class LastDocumentTests
{
    private static LastDocument Start() => new(42, 100, DocumentOrigin.NewForFileOnly);
    private static DocumentSample At(long ms, int? count = 0) => new(ms, 42, 100, count);
    private static readonly DocumentSample Close = At(1000) with { LastClosed = true };
    private static readonly DocumentSample Choose = At(6000) with { Choice = DocumentChoice.RequestNativeExit };

    private static LastDocument Verifying()
    {
        var observer = Start();
        Assert.Equal(DocumentStage.Waiting, observer.Observe(At(0)));
        Assert.Equal(DocumentStage.Editing, observer.Observe(At(100, 2)));
        Assert.Equal(DocumentStage.Editing, observer.Observe(At(200, 1)));
        Assert.Equal(DocumentStage.SavePrompt, observer.Observe(At(300, 1) with { SavePrompt = true }));
        Assert.Equal(DocumentStage.Verifying, observer.Observe(Close));
        Assert.Equal(DocumentStage.Verifying, observer.Observe(At(3000)));
        Assert.Equal(DocumentStage.Verifying, observer.Observe(At(5000)));
        return observer;
    }

    [Fact] public void StableEmptyNeedsCurrentChoiceAndOnlySuggestsOnce()
    {
        var observer = Verifying();
        Assert.Equal(DocumentStage.Verifying, observer.Observe(Choose with { Milliseconds = 5999 }));
        Assert.Equal(DocumentStage.AwaitingChoice, observer.Observe(At(6000)));
        Assert.Equal(DocumentStage.SuggestNativeExit, observer.Observe(Choose with { Milliseconds = 6001 }));
        Assert.False(observer.ActionAuthorized);
        Assert.Equal(DocumentStage.Retain, observer.Observe(Choose with { Milliseconds = 6002 }));
    }

    [Fact] public void RequiresFileOnlyLaunchAndWitnessedTransition()
    {
        foreach (var observer in new LastDocument[] { new(42, 100, DocumentOrigin.PreExisting),
            new(42, 100, DocumentOrigin.Unknown), new(0, 100, DocumentOrigin.NewForFileOnly) })
            Assert.Equal(DocumentStage.Retain, observer.Observe(At(0, 1)));
        Assert.Equal(DocumentStage.Retain, Start().Observe(Close));
        foreach (var sample in new[] { At(1000), Close with { Count = null }, Close with { Count = 1 },
            Close with { SavePrompt = true }, Close with { Cancelled = true } })
        {
            var observer = Start();
            observer.Observe(At(0, 1));
            Assert.Equal(DocumentStage.Retain, observer.Observe(sample));
        }
    }

    [Fact] public void CancelDuringPromptCannotBeOverriddenByLaterClose()
    {
        var observer = Start();
        observer.Observe(At(0, 1));
        observer.Observe(At(100, 1) with { SavePrompt = true });
        Assert.Equal(DocumentStage.Retain, observer.Observe(At(200, 1) with { Cancelled = true }));
        Assert.Equal(DocumentStage.Retain, observer.Observe(Close));
    }

    [Fact] public void ProtectionWinsEvenOnChoiceSampleAndCannotRearm()
    {
        foreach (var sample in new DocumentSample?[] { null, Choose with { Count = null }, Choose with { Count = -1 },
            Choose with { Count = 1 }, Choose with { ProcessId = 43 }, Choose with { Created = 101 },
            Choose with { SavePrompt = true }, Choose with { Cancelled = true }, Choose with { HomeInUse = true },
            Choose with { TaskActive = true }, Choose with { FocusLost = true }, Choose with { SamplingGap = true },
            Choose with { Milliseconds = 7001 }, Choose with { Milliseconds = 5000 }, Choose with { Milliseconds = 4999 },
            Choose with { Choice = DocumentChoice.KeepOpen }, Choose with { Choice = (DocumentChoice)99 } })
        {
            var observer = Verifying();
            Assert.Equal(DocumentStage.Retain, observer.Observe(sample));
            Assert.Equal(DocumentStage.Retain, observer.Observe(Choose with { Milliseconds = 7002 }));
            Assert.False(observer.ActionAuthorized);
        }
    }
}

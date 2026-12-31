namespace BTM.Core;

public enum DocumentOrigin { Unknown, NewForFileOnly, PreExisting }
public enum DocumentChoice { Undecided, KeepOpen, RequestNativeExit }
public enum DocumentStage { Waiting, Editing, SavePrompt, Verifying, AwaitingChoice, Retain, SuggestNativeExit }

// Count covers the whole bound application, not just its foreground window.
// LastClosed is a confirmed close event, not a disappearance or a close request.
public sealed record DocumentSample(long Milliseconds, int ProcessId, long Created, int? Count,
    bool LastClosed = false, bool SavePrompt = false, bool Cancelled = false,
    bool HomeInUse = false, bool TaskActive = false, bool FocusLost = false, bool SamplingGap = false,
    DocumentChoice Choice = DocumentChoice.Undecided);

// One observation per file launch. The suggestion is returned once, never an execution ticket.
public sealed class LastDocument(int processId, long created, DocumentOrigin origin)
{
    private const long MaxGapMs = 2000, StableMs = 5000;
    private readonly Lock gate = new();
    private long last = -1, emptySince = -1;
    private bool sawDocument, finished;
    public bool ActionAuthorized => false;

    public DocumentStage Observe(DocumentSample? sample)
    {
        lock (gate)
        {
            if (finished) return DocumentStage.Retain;
            finished = true; // Only explicitly continuing states accept another sample.
            if (origin != DocumentOrigin.NewForFileOnly || processId <= 0 || created <= 0 ||
                sample is not { Count: >= 0 } || sample.ProcessId != processId || sample.Created != created ||
                sample.Milliseconds <= last || last >= 0 && sample.Milliseconds - last > MaxGapMs ||
                sample.SamplingGap || sample.FocusLost || sample.HomeInUse || sample.TaskActive || sample.Cancelled ||
                sample.Choice is not (DocumentChoice.Undecided or DocumentChoice.RequestNativeExit))
                return DocumentStage.Retain;

            last = sample.Milliseconds;
            if (sample.Count > 0)
            {
                if (emptySince >= 0 || sample.LastClosed) return DocumentStage.Retain;
                sawDocument = true;
                finished = false;
                return sample.SavePrompt ? DocumentStage.SavePrompt : DocumentStage.Editing;
            }

            if (sample.SavePrompt) return DocumentStage.Retain;
            if (!sawDocument)
            {
                if (sample.LastClosed) return DocumentStage.Retain;
                finished = false;
                return DocumentStage.Waiting;
            }
            if (emptySince < 0)
            {
                if (!sample.LastClosed) return DocumentStage.Retain;
                emptySince = last;
            }
            else if (sample.LastClosed) return DocumentStage.Retain;
            bool stable = last - emptySince >= StableMs;
            // Never carry an earlier choice across a prompt or the verification interval.
            if (stable && sample.Choice == DocumentChoice.RequestNativeExit)
                return DocumentStage.SuggestNativeExit;

            finished = false;
            return stable ? DocumentStage.AwaitingChoice : DocumentStage.Verifying;
        }
    }
}

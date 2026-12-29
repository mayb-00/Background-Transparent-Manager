using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BTM.Core;

public sealed record ClosePreference(string Page, string Route);
public sealed record ImageStamp(string File, string Signer, string Digest);
public sealed record OfflineProfile(string Id, string Name, string Folder, string Version, string EvidenceVersion,
    string Guide, string MenuExit, string Residual, ImageStamp[] Images, string MapDigest, string StudyDigest, string ReviewedVersion, bool TrackLauncher = false, BackgroundTree? Tree = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ServiceBoundary? Service { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ExitPair? Pair { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool ManualClose { get; init; }
    private readonly ClosePreference? closePreference;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ClosePreference? ClosePreference
    {
        get => closePreference;
        init => closePreference = value ?? throw new JsonException();
    }
    private readonly string[]? taskChecks;
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? TaskChecks
    {
        get => taskChecks?.ToArray();
        init => taskChecks = value?.ToArray() ?? throw new JsonException();
    }
    [JsonIgnore] public bool Current => Version == ReviewedVersion;
}

// The trust record belongs to the build, never to the external package.
public sealed record OfflineCatalog(int Schema, OfflineProfile[] Profiles)
{
    private static readonly JsonSerializerOptions Options = new()
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true, AllowDuplicateProperties = false, MaxDepth = 8
    };
    public static OfflineCatalog Decode(byte[] data)
    {
        if (data.Length is < 2 or > 262144) throw new InvalidDataException();
        var book = JsonSerializer.Deserialize<OfflineCatalog>(data, Options) ?? throw new InvalidDataException();
        static bool Digest(string s) => s.Length == 64 && s.All(Uri.IsHexDigit);
        static bool Plain(string s) => s == s.Trim() && s.All(c => !char.IsControl(c) &&
            char.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.Format);
        if (book.Schema is not (1 or 2 or 3) || book.Profiles.Length is < 1 or > 64 || book.Profiles.Any(p => p == null) ||
            book.Profiles.DistinctBy(p => p.Id).Count() != book.Profiles.Length) throw new InvalidDataException();
        bool withChecks = book.Schema >= 2;
        foreach (var p in book.Profiles)
        {
            if ((p.ClosePreference != null) != (book.Schema == 3)) throw new InvalidDataException();
            if (p.ClosePreference is { } pref && ((pref.Page == "") != (pref.Route == "") ||
                !Regex.IsMatch(pref.Page, @"\A[a-z0-9-]{0,48}\z") || !Plain(pref.Route) || pref.Route.Length > 120))
                throw new InvalidDataException();
            if ((p.TaskChecks != null) != withChecks || p.TaskChecks != null && !TaskChecklist.Valid(p.TaskChecks))
                throw new InvalidDataException();
            if (!Regex.IsMatch(p.Id, @"\A[a-z][a-z0-9-]{0,47}\z") || !Plain(p.Guide) || p.Guide.Length is < 1 or > 240 ||
                !Plain(p.MenuExit) || p.MenuExit.Length > 32 || !p.MenuExit.StartsWith("退出", StringComparison.Ordinal) && p.MenuExit != "" ||
                p.MenuExit is "退出登录" or "退出账号" or "退出会议" || !Plain(p.EvidenceVersion) || p.EvidenceVersion.Length is 0 or > 64 ||
                !Plain(p.ReviewedVersion) || p.ReviewedVersion.Length is 0 or > 64 || !Digest(p.MapDigest) || !Digest(p.StudyDigest) || p.Images.Length is < 1 or > 32 ||
                p.Images.Any(i => i == null || string.IsNullOrWhiteSpace(i.Signer) || !Plain(i.Signer) || !Digest(i.Digest)) ||
                p.Residual != "" && !p.Images.Skip(1).Any(i => i.File == p.Residual && i.Signer == p.Images[0].Signer))
                throw new InvalidDataException();
            if (p.Service?.ValidFor(p) == false || p.Pair?.ValidFor(p) == false || p.Tree != null && !p.Tree.ValidFor(p)) throw new InvalidDataException();
            new StudyRule(1, p.Name, p.Folder, p.Images[0].Signer, p.Version,
                p.Images.Select((i,n) => new ProgramRule(i.File, n == 0 ? Role.Main : Role.Background, p.Id)).ToArray(), []).Validate();
            if (book.Profiles.Any(other => other != p && (other.Folder + "\\").StartsWith(p.Folder + "\\", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidDataException();
        }
        return book;
    }

    public static OfflineCatalog Verify(byte[] data, byte[] signature, byte[] buildTrust)
    {
        if (data.Length > 262144 || signature.Length != 64 || buildTrust.Length != 123 ||
            !SHA256.HashData(data).AsSpan().SequenceEqual(buildTrust.AsSpan(0, 32))) throw new InvalidDataException();
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(buildTrust.AsSpan(32), out int read);
        if (read != 91 || !key.VerifyData(data, signature, HashAlgorithmName.SHA256)) throw new InvalidDataException();
        return Decode(data);
    }
}

public enum DeskAction { CloseWindow, RequestExit, FinishResidual, FinishLauncher, FinishTreeRoot, FinishParent }
public sealed record DeskPin(int Id, long Created, string File, long Window, uint WindowThread = 0, int Parent = 0);
public sealed class DeskApproval
{
    private readonly DeskPin[] snapshot;
    private readonly long start = Environment.TickCount64;
    private readonly OfflineProfile profile;
    private readonly string root;
    private readonly DeskAction action;
    private readonly Lock gate = new();
    private enum Phase { New, Claimed, Spent }
    private Phase state;
    public DeskApproval(OfflineProfile profile, string root, DeskAction action, DeskPin[] pins)
    {
        if (!profile.Current || string.IsNullOrWhiteSpace(root) || !Enum.IsDefined(action)) throw new InvalidDataException();
        this.profile = profile;
        this.root = root;
        this.action = action;
        if (pins.Length is < 1 or > 128 || pins.Any(p => p.Id <= 0 || p.Created <= 0) || pins.DistinctBy(p => p.Id).Count() != pins.Length)
            throw new InvalidDataException();
        snapshot = pins.OrderBy(p => p.Id).ToArray();
    }
    public static bool SameWindowOwner(DeskPin pin, int owner, uint thread) =>
        pin.Window != 0 && owner > 0 && owner == pin.Id && thread != 0 && thread == pin.WindowThread;

    public static bool InTime(long elapsed) => elapsed is >= 0 and < 60000;
    public void Claim(OfflineProfile target, string? folder, DeskAction requested)
    {
        // Never reuse the terminal state as a temporary reservation. No callbacks or I/O under the lock.
        lock (gate)
        {
            bool valid = state == Phase.New && ReferenceEquals(profile, target) && folder == root && requested == action &&
                InTime(Environment.TickCount64 - start);
            state = valid ? Phase.Claimed : Phase.Spent;
            if (!valid) throw new InvalidOperationException();
        }
    }
    private void BeginDispatch()
    {
        lock (gate)
        {
            bool valid = state == Phase.Claimed;
            state = Phase.Spent;
            if (!valid) throw new InvalidOperationException();
        }
    }
    public void Consume(DeskPin[] current)
    {
        BeginDispatch();
        if (profile.ManualClose || action != DeskAction.CloseWindow || snapshot.Count(p => p.Window != 0) != 1 ||
            !snapshot.Any(p => p.Window != 0 && p.WindowThread != 0 && p.File == profile.Images[0].File))
            throw new InvalidOperationException();
        Validate(current);
    }
    private void Validate(DeskPin[] current)
    {
        if (!InTime(Environment.TickCount64 - start) ||
            !snapshot.SequenceEqual(current.OrderBy(p => p.Id))) throw new InvalidOperationException("组件、窗口或确认有效期变化，请重新核对。");
    }
    public void ConsumeResidual(DeskPin[] current, Func<bool> independent)
    {
        BeginDispatch();
        if (action != DeskAction.FinishResidual || !CanFinish(profile, current) || !independent())
            throw new InvalidOperationException();
        Validate(current);
    }
    public DeskPin ConsumeParent(DeskPin[] current, Func<bool> verified)
    {
        BeginDispatch();
        if (action != DeskAction.FinishParent || profile.Pair?.Select(profile, current) is not { } target || !verified())
            throw new InvalidOperationException();
        Validate(current);
        return target;
    }
    public DeskPin ConsumeTree(DeskPin[] current, DeskPin[]? witnessed = null, bool document = false)
    {
        BeginDispatch();
        Validate(current);
        var selected = witnessed == null ? (document ? null : profile.Tree?.Select(current)) :
            document ? profile.Tree?.SelectDocument(witnessed, current) : profile.Tree?.SelectPeer(witnessed, current);
        if (action != DeskAction.FinishTreeRoot || selected is not { } pin)
            throw new InvalidOperationException();
        return pin;
    }
    public void ConsumeLauncher(DeskPin[] current, DeskPin launched, DeskPin closed, int parent)
    {
        BeginDispatch();
        if (action != DeskAction.FinishLauncher || !profile.TrackLauncher || current.Length != 1 ||
            current[0] != launched || launched.Window != 0 || launched.File != profile.Images[0].File ||
            closed.File != launched.File || closed.Id == launched.Id || parent != launched.Id ||
            closed.Id <= 0 || closed.Created <= launched.Created || closed.Window == 0 || closed.WindowThread == 0) throw new InvalidOperationException();
        Validate(current);
    }
    public void ConsumeMenu(DeskPin[] current, int owner, long handle, uint popupThread = 0, uint originalThread = 0)
    {
        BeginDispatch();
        if (action != DeskAction.RequestExit || profile.MenuExit.Length == 0 || handle == 0 || !snapshot.Any(p => p.Id == owner))
            throw new InvalidOperationException();
        var prior = snapshot.Single(p => p.Id == owner);
        // A verified popup may temporarily lead Z-order. Never normalize a lost original window.
        bool coexist = prior.Window != 0 && prior.Window != handle && prior.WindowThread != 0 &&
            originalThread == prior.WindowThread && popupThread == originalThread;
        // A popup can coexist without taking over MainWindowHandle. Still require evidence
        // of the original thread; equality of the process snapshots alone is insufficient.
        if (prior.Window != 0 && !coexist && (prior.Window != handle || prior.WindowThread != popupThread) ||
            prior.Window == 0 && popupThread == 0 && !current.Any(p => p.Id == owner && p.Window == handle))
            throw new InvalidOperationException();
        Validate(current.Select(p => p.Id == owner && p.Window == handle && p.WindowThread == popupThread &&
            (prior.Window == 0 || coexist) ? p with { Window = prior.Window, WindowThread = prior.WindowThread } : p).ToArray());
    }
    public static bool SameElement(int[]? id, int[]? parent, int[]? current, int[]? container) =>
        id is { Length: > 0 } && parent is { Length: > 0 } && current != null && container != null &&
        id.SequenceEqual(current) && parent.SequenceEqual(container);

    public static bool CanFinish(OfflineProfile p, DeskPin[] pins) => p.Current && p.Residual.Length > 0 &&
        pins is [{ Id: > 0, Created: > 0, Window: 0, WindowThread: 0 }] && pins[0].File == p.Residual;
}

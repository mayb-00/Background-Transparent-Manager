using BTM.Core;
using System.Security.Cryptography;
using System.Text.Json;
using Xunit;

namespace BTM.Core.Tests;

public class OfflineCatalogTests
{
    private static readonly string Hash = new('A', 64);
    private static readonly OfflineProfile Card = new("player", "player", @"Example\Player", "1.0", "1.0", "close", "退出播放器", "helper.exe",
        [new("main.exe", "Example Co", Hash), new("helper.exe", "Example Co", Hash)], Hash, Hash, "1.0");
    private static readonly DeskPin Only = new(12, 25, "helper.exe", 0);
    private static byte[] Encode(params OfflineProfile[] profiles) => JsonSerializer.SerializeToUtf8Bytes(new OfflineCatalog(1, profiles));

    [Theory]
    [InlineData(0, 0, "not-found")]
    [InlineData(0, 1, "scope")]
    [InlineData(1, 0, "unique")]
    [InlineData(1, 1, "scope")]
    [InlineData(2, 0, "ambiguous")]
    [InlineData(2, 1, "ambiguous")]
    public void OtherVolumesAreNotSilentlyIgnored(int direct, int uncertain, string result) =>
        Assert.Equal(result, ImageReview.Scope(direct, uncertain));

    [Fact] public void UnusedImageChangesAreNotPassedToSignatureChecks()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var raw = new byte[] { 1, 2, 3 };
            var stamp = Card.Images[1] with { Digest = Convert.ToHexString(SHA256.HashData(raw)) };
            var card = Card with { Images = [Card.Images[0], stamp] };
            var path = Path.Combine(dir.FullName, stamp.File);
            bool called = false;
            ImageReview Inspect() => ImageReview.Inspect(dir.FullName, card, 1, (_, _) => called = true);
            Assert.Equal("missing", Inspect().State);
            File.WriteAllBytes(path, [3, 2, 1]);
            Assert.Equal("changed", Inspect().State);
            Assert.False(called);
            File.WriteAllBytes(path, raw);
            Assert.Equal("signer", ImageReview.Inspect(dir.FullName, card, 1, (_, _) => false).State);
            var result = Inspect();
            Assert.True(called);
            Assert.Equal("matched", result.State);
            Assert.False(result.ActionAuthorized);
            var escape = card with { Images = [stamp with { File = Path.Combine("..", "file") }] };
            Assert.Equal("scope", ImageReview.Inspect(dir.FullName, escape, 0, (_, _) => true).State);
        }
        finally { dir.Delete(true); }
    }

    [Fact] public void InquiryHistoryCanOnlyRemoveMethodsWithinItsBinding()
    {
        var profile = Card with { TaskChecks = Enum.GetNames<TaskDomain>() };
        var seed = TaskInquiry.Plan(profile);
        Assert.Equal(9, seed.Questions.Length);
        var gaps = seed.Questions.SelectMany(q => q.Methods.Select(m => new InquiryGap(q.Domain, m, "unavailable"))).ToArray();
        var full = new InquiryHistory(seed.Binding, gaps);
        var blocked = TaskInquiry.Plan(profile, full);
        Assert.All(blocked.Questions, q => Assert.Equal("unresolved", q.Next));
        Assert.False(blocked.IdleConfirmed);
        Assert.False(blocked.ActionAuthorized);
        Assert.True(blocked.ReviewRequired);
        var one = TaskInquiry.Plan(profile, new(seed.Binding, [new("Playback", "main-controls", "timeout")]));
        Assert.DoesNotContain("main-controls", one.Questions.Single(q => q.Domain == "Playback").Methods);
        Assert.Equal(gaps.Length - 1, one.Questions.Sum(q => q.Methods.Length));
        Assert.Throws<InvalidDataException>(() => TaskInquiry.Plan(Card));
        Assert.Throws<InvalidDataException>(() => TaskInquiry.Plan(profile with { ReviewedVersion = "other" }));
        Assert.Throws<InvalidDataException>(() => TaskInquiry.Plan(profile with { Id = "other" }, full));
        Assert.Throws<InvalidDataException>(() => TaskInquiry.Plan(profile with { TaskChecks = ["Edit"] }, full));
        foreach (InquiryGap[] bad in new InquiryGap[][] { [null!], [gaps[0], gaps[0]],
            [new("Playback", "sync-roster", "unavailable")], [new("Playback", "main-controls", "authorized")],
            [new("playback", "media-clock", "timeout")] })
            Assert.Throws<InvalidDataException>(() => TaskInquiry.Plan(profile, new(seed.Binding, bad)));
    }

    [Fact] public void TaskChecksAreReviewedQuestionsNotExecutionFields()
    {
        var original = OfflineCatalog.Decode(Encode(Card)).Profiles.Single();
        Assert.Null(original.TaskChecks);
        var upgraded = Card with { TaskChecks = Enum.GetNames<TaskDomain>() };
        static byte[] V2(params OfflineProfile[] cards) => JsonSerializer.SerializeToUtf8Bytes(new OfflineCatalog(2, cards));
        Assert.Throws<InvalidDataException>(() => OfflineCatalog.Decode(Encode(upgraded)));
        Assert.Throws<InvalidDataException>(() => OfflineCatalog.Decode(V2(Card)));
        var decoded = OfflineCatalog.Decode(V2(upgraded)).Profiles.Single();
        Assert.Equal(upgraded.TaskChecks, decoded.TaskChecks);
        var originalChecks = new[] { "Edit" };
        var guarded = Card with { TaskChecks = originalChecks };
        originalChecks[0] = "Meeting";
        guarded.TaskChecks![0] = "Audio";
        Assert.Equal("Edit", guarded.TaskChecks![0]);
        Assert.Equal(original.Residual, decoded.Residual);
        Assert.Contains("不确定时请保留", TaskChecklist.Describe(decoded.TaskChecks));
        Assert.Contains("未配置", TaskChecklist.Describe(null));
        foreach (string[] invalid in new string[][] { [], ["0"], ["meeting"], ["Edit "], ["Edit", "Edit"], [null!], ["Action"] })
            Assert.Throws<InvalidDataException>(() => OfflineCatalog.Decode(V2(Card with { TaskChecks = invalid })));
        Assert.Throws<JsonException>(() => OfflineCatalog.Decode(System.Text.Encoding.UTF8.GetBytes(
            System.Text.Encoding.UTF8.GetString(Encode(Card)).Replace("\"Id\":", "\"TaskChecks\":null,\"Id\":"))));
        Assert.Throws<InvalidDataException>(() => OfflineCatalog.Decode(V2(upgraded, Card with { Id = "other", Folder = @"Example\Other" })));
    }

    [Fact] public void PublicationCommitsOnlyAfterReadbackAndDoesNotDependOnStdout()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            string target = Path.Combine(folder.FullName, "edition");
            var data = Encode(Card);
            Assert.Throws<IOException>(() => EditionWriter.Publish(data, target, _ => { },
                write: (_, _) => throw new IOException()));
            Assert.Throws<IOException>(() => EditionWriter.Publish(data, target, _ => { },
                read: _ => throw new IOException()));
            foreach (string name in new[] { "edition.pin", "edition.sig", "edition.json" })
            {
                Assert.Throws<InvalidDataException>(() => EditionWriter.Publish(data, target, _ => { }, read: path =>
                {
                    var content = File.ReadAllBytes(path);
                    if (Path.GetFileName(path) == name) content[0] ^= 1;
                    return content;
                }));
                Assert.Empty(folder.GetFileSystemInfos());
            }
            EditionWriter.Publish(data, target, _ => throw new IOException());
            byte[] Load(string name) => File.ReadAllBytes(Path.Combine(target, name));
            byte[] pin = Load("edition.pin");
            Assert.Single(OfflineCatalog.Verify(Load("edition.json"), Load("edition.sig"), pin).Profiles);
            Assert.Throws<IOException>(() => EditionWriter.Publish(data, target, _ => { }));
            Assert.Equal(pin, Load("edition.pin"));
            Assert.Single(folder.GetFileSystemInfos());
        }
        finally { folder.Delete(true); }
    }
    [Fact] public void BoundToBuild()
    {
        var bytes = Encode(Card);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        byte[] trust = [.. SHA256.HashData(bytes), .. key.ExportSubjectPublicKeyInfo()];
        var signature = key.SignData(bytes, HashAlgorithmName.SHA256);
        Assert.True(OfflineCatalog.Verify(bytes, signature, trust).Profiles.Single().Current);
        signature[0] ^= 1;
        Assert.Throws<InvalidDataException>(() => OfflineCatalog.Verify(bytes, signature, trust));
        signature[0] ^= 1;
        bytes[1] ^= 1;
        Assert.Throws<InvalidDataException>(() => OfflineCatalog.Verify(bytes, signature, trust));
    }
    [Fact] public void RejectsScopeCollisionAndMainAsFallback()
    {
        Assert.Throws<InvalidDataException>(() => OfflineCatalog.Decode(Encode(Card, Card with { Id = "other" })));
        Assert.Throws<InvalidDataException>(() => OfflineCatalog.Decode(Encode(Card with { Residual = "main.exe" })));
        Assert.Throws<InvalidDataException>(() => OfflineCatalog.Decode(Encode(Card with { MenuExit = "退出登录" })));
        Assert.False((Card with { Version = "1.0.1" }).Current);
    }
    [Fact] public void InvalidatesOnAnyChange()
    {
        foreach (var other in new[] { Only with { Created = 26 }, Only with { Id = 13 }, Only with { Window = 1 }, Only with { File = "main.exe" } })
        {
            var grant = New();
            grant.Claim(Card, "root", DeskAction.FinishResidual);
            Assert.Throws<InvalidOperationException>(() => grant.ConsumeResidual([other], () => true));
            Assert.Throws<InvalidOperationException>(() => grant.Consume([Only]));
            Assert.False(DeskApproval.CanFinish(Card, [Only, other]));
        }
        Assert.False(DeskApproval.CanFinish(Card, [Only with { Window = 1 }]));
    }
    private static DeskApproval New() => new(Card, "root", DeskAction.FinishResidual, [Only]);
    [Fact] public void MenuIdentityIncludesContainer()
    {
        Assert.True(DeskApproval.SameElement([1, 2], [3], [1, 2], [3]));
        Assert.False(DeskApproval.SameElement([1, 2], [3], [1, 4], [3]));
        Assert.False(DeskApproval.SameElement([1, 2], [3], [1, 2], [5]));
        Assert.False(DeskApproval.SameElement([], [], [], []));
        Assert.False(DeskApproval.SameElement([1], null, [1], null));
    }
    [Fact] public void MenuCannotReplaceAnExistingWindow()
    {
        static DeskApproval Grant(long old)
        {
            var ticket = new DeskApproval(Card, "root", DeskAction.RequestExit, [Only with { Window = old }]);
            ticket.Claim(Card, "root", DeskAction.RequestExit);
            return ticket;
        }
        DeskPin[] menu = [Only with { Window = 90 }];
        Grant(0).ConsumeMenu(menu, Only.Id, 90);
        Grant(90).ConsumeMenu(menu, Only.Id, 90);
        Assert.Throws<InvalidOperationException>(() => Grant(80).ConsumeMenu(menu, Only.Id, 90));
        Assert.Throws<InvalidOperationException>(() => Grant(0).ConsumeMenu(menu, Only.Id, 91));
        Assert.Throws<InvalidOperationException>(() => Grant(0).ConsumeMenu(menu, 99, 90));
    }
    [Fact] public void PopupMayLeadOnlyWithOriginalAliveOnSameThread()
    {
        static DeskApproval Grant()
        {
            var grant = new DeskApproval(Card, "root", DeskAction.RequestExit, [Only with { Window = 10, WindowThread = 3 }]);
            grant.Claim(Card, "root", DeskAction.RequestExit);
            return grant;
        }
        DeskPin[] pins = [Only with { Window = 20, WindowThread = 3 }];
        Grant().ConsumeMenu(pins, Only.Id, 20, 3, 3);
        DeskPin[] original = [Only with { Window = 10, WindowThread = 3 }];
        Grant().ConsumeMenu(original, Only.Id, 20, 3, 3);
        Assert.Throws<InvalidOperationException>(() => Grant().ConsumeMenu(original, Only.Id, 20, 4, 3));
        Assert.Throws<InvalidOperationException>(() => Grant().ConsumeMenu(original, Only.Id, 20, 3, 0));
        Assert.Throws<InvalidOperationException>(() => Grant().ConsumeMenu(original, Only.Id, 10, 4, 3));
        Assert.Throws<InvalidOperationException>(() => Grant().ConsumeMenu(pins, Only.Id, 20, 3, 0));
        Assert.Throws<InvalidOperationException>(() => Grant().ConsumeMenu(pins, Only.Id, 20, 3, 4));
        Assert.Throws<InvalidOperationException>(() => Grant().ConsumeMenu(pins, Only.Id, 20, 4, 3));
        Assert.Throws<InvalidOperationException>(() => Grant().ConsumeMenu(pins, Only.Id, 21, 3, 3));
    }
    [Fact] public void LauncherRequiresExplicitProfileAndOriginalDirectChild()
    {
        var root = new DeskPin(100, 1000, "main.exe", 0);
        var child = new DeskPin(101, 1001, "main.exe", 44, 8);
        void Finish(bool enabled, DeskPin closed, int parent, params DeskPin[] live)
        {
            var card = Card with { TrackLauncher = enabled };
            var approval = new DeskApproval(card, "root", DeskAction.FinishLauncher, [root]);
            approval.Claim(card, "root", DeskAction.FinishLauncher);
            approval.ConsumeLauncher(live, root, closed, parent);
        }
        Finish(true, child, 100, root);
        Assert.Throws<InvalidOperationException>(() => Finish(false, child, 100, root));
        Assert.Throws<InvalidOperationException>(() => Finish(true, child, 99, root));
        Assert.Throws<InvalidOperationException>(() => Finish(true, child, 100, root, child));
        Assert.Throws<InvalidOperationException>(() => Finish(true, child, 100, root with { Created = 2000 }));
        Assert.Throws<InvalidOperationException>(() => Finish(true, child with { Window = 0 }, 100, root));
        Assert.Throws<InvalidOperationException>(() => Finish(true, child with { File = "helper.exe" }, 100, root));
    }
    [Fact] public void ServiceOrChildAppearingAtFinalCheckBurnsGrant()
    {
        var ticket = New();
        ticket.Claim(Card, "root", DeskAction.FinishResidual);
        Assert.Throws<InvalidOperationException>(() => ticket.ConsumeResidual([Only], () => false));
        Assert.Throws<InvalidOperationException>(() => ticket.ConsumeResidual([Only], () => true));
    }
    [Fact] public void CloseRequiresOneIdentifiedMainWindow()
    {
        var main = Only with { File = "main.exe", Window = 80, WindowThread = 3 };
        void Close(params DeskPin[] pins)
        {
            var grant = new DeskApproval(Card, "root", DeskAction.CloseWindow, pins);
            grant.Claim(Card, "root", DeskAction.CloseWindow);
            grant.Consume(pins);
        }
        Close(main);
        Assert.Throws<InvalidOperationException>(() => Close(Only));
        Assert.Throws<InvalidOperationException>(() => Close(main with { WindowThread = 0 }));
        Assert.Throws<InvalidOperationException>(() => Close(main with { File = Only.File }));
        Assert.Throws<InvalidOperationException>(() => Close(main, main with { Id = 80, Window = 81 }));
    }
    [Fact] public void OnlyOneClaimAndDispatch()
    {
        var grant = New();
        Assert.Throws<InvalidOperationException>(() => grant.Claim(Card, "root", DeskAction.CloseWindow));
        Assert.Throws<InvalidOperationException>(() => grant.Claim(Card, "root", DeskAction.FinishResidual));
        Assert.Throws<InvalidOperationException>(() => New().Claim(Card, "elsewhere", DeskAction.FinishResidual));
        Assert.Throws<InvalidOperationException>(() => New().Claim(Card with { Id = "other" }, "root", DeskAction.FinishResidual));
        grant = New();
        grant.Claim(Card, "root", DeskAction.FinishResidual);
        grant.ConsumeResidual([Only], () => true);
        Assert.Throws<InvalidOperationException>(() => grant.ConsumeResidual([Only], () => true));
    }
    [Fact] public async Task ContendingClaimsAndDispatchCannotResurrectASpentTicket()
    {
        static async Task<int> Race(Action a, Action b)
        {
            using var start = new Barrier(2);
            int successes = 0;
            void Run(Action call)
            {
                if (!start.SignalAndWait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
                try { call(); Interlocked.Increment(ref successes); }
                catch (InvalidOperationException) { }
            }
            Task Start(Action action) => Task.Factory.StartNew(() => Run(action), CancellationToken.None,
                TaskCreationOptions.LongRunning, TaskScheduler.Default);
            await Task.WhenAll(Start(a), Start(b));
            return successes;
        }
        for (int i = 0; i < 8; i++)
        {
            var ticket = New();
            void Claim() => ticket.Claim(Card, "root", DeskAction.FinishResidual);
            void Consume() => ticket.ConsumeResidual([Only], () => true);
            Assert.Equal(1, await Race(Claim, Claim));
            Assert.Throws<InvalidOperationException>(Consume);
            ticket = New();
            Assert.InRange(await Race(Claim, () => ticket.Claim(Card, "wrong", DeskAction.FinishResidual)), 0, 1);
            Assert.Throws<InvalidOperationException>(Consume);
            ticket = New();
            Claim();
            Assert.Equal(1, await Race(Consume, Consume));
            Assert.Throws<InvalidOperationException>(Consume);
            ticket = New();
            Assert.Contains(await Race(Claim, Consume), new[] { 0, 2 });
            Assert.Throws<InvalidOperationException>(Consume);
            Assert.Throws<InvalidOperationException>(Claim);
        }
    }
    [Fact] public void CannotBypassFinalChecksOrUseExpiredApproval()
    {
        var grant = New();
        grant.Claim(Card, "root", DeskAction.FinishResidual);
        Assert.Throws<InvalidOperationException>(() => grant.Consume([Only]));
        Assert.False(DeskApproval.InTime(-1));
        Assert.True(DeskApproval.InTime(59999));
        Assert.False(DeskApproval.InTime(60000));
    }
}

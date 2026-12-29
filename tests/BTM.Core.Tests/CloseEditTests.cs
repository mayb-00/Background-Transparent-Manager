using System.Text;
using BTM.Core;
using Xunit;
namespace BTM.Core.Tests;

public class CloseEditTests
{
    private static readonly string Binding = new('A', 64);
    private const string Key = "state.close";

    [Theory]
    [InlineData(CloseMode.Confirm, 0)]
    [InlineData(CloseMode.Direct, 1)]
    public void ExactByteRoundTripWithMultibytePrefix(CloseMode mode, int value)
    {
        var bytes = Encoding.UTF8.GetBytes("{\r\n \"中文\": [1,0,{\"nested\":0}],\"state.close\" : " + value + ", \"tail\":1}\r\n");
        var copy = bytes.ToArray();
        var plan = CloseEdit.Prepare(bytes, Key, Binding, mode);
        Assert.Equal(SettingReturn.Original, plan.Inspect(bytes, Key, Binding));
        Assert.Throws<InvalidOperationException>(() => plan.Plan(bytes, Key, Binding, true));
        var patch = plan.Plan(bytes, Key, Binding, false);
        bytes[patch.Offset] = patch.Value;
        Assert.Equal(1, bytes.Zip(copy).Count(p => p.First != p.Second));
        Assert.Equal(plan.Target, SavedClose.Decode(bytes, Key, 0, 1));
        Assert.Equal(SettingReturn.Changed, plan.Inspect(bytes, Key, Binding));
        Assert.Throws<InvalidOperationException>(() => plan.Plan(bytes, Key, Binding, false));
        var back = plan.Plan(bytes, Key, Binding, true);
        Assert.Equal(patch.Offset, back.Offset);
        bytes[back.Offset] = back.Value;
        Assert.Equal(copy, bytes);
    }

    [Fact] public void ExclusiveRoundTripRequiresOneSessionPerDirection()
    {
        var path = Path.GetTempFileName();
        try
        {
            byte[] initial = "{\"state.close\":0,\"other\":1}"u8.ToArray();
            File.WriteAllBytes(path, initial);
            var edit = CloseEdit.Prepare(initial, Key, Binding, CloseMode.Confirm);
            using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Throws<IOException>(() => File.OpenRead(path).Dispose());
                var cancelled = new CloseEditSession(edit, Key, Binding, false);
                Assert.Throws<OperationCanceledException>(() => cancelled.Commit(file, edit, new CancellationToken(true)));
                Assert.Throws<InvalidOperationException>(() => cancelled.Commit(file, edit, default));
                var rejected = new CloseEditSession(edit, Key, Binding, false);
                Assert.Throws<InvalidOperationException>(() => rejected.Commit(file, edit with { Before = Binding }, default));
                var session = new CloseEditSession(edit, Key, Binding, false);
                Assert.Equal(SettingReturn.Changed, session.Commit(file, edit, default));
                Assert.Throws<InvalidOperationException>(() => session.Commit(file, edit, default));
            }
            byte[] changed = File.ReadAllBytes(path);
            Assert.Equal(SettingReturn.Changed, edit.Inspect(changed, Key, Binding));
            File.AppendAllText(path, " ");
            using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Throws<InvalidOperationException>(() => new CloseEditSession(edit, Key, Binding, true).Commit(file, edit, default));
            Assert.Equal(changed.Append((byte)' ').ToArray(), File.ReadAllBytes(path));
            File.WriteAllBytes(path, changed);
            using (var file = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal(SettingReturn.Original, new CloseEditSession(edit, Key, Binding, true).Commit(file, edit, default));
            Assert.Equal(initial, File.ReadAllBytes(path));
        }
        finally { File.Delete(path); }
    }

    [Fact] public void NoFallbackOnAmbiguousTokens()
    {
        foreach (string data in new[] { "{}", "{\"state.close\":0,\"STATE.CLOSE\":1}", "{\"state.close\":0,\"a\":{\"state.close\":0}}",
            "{\"state.close\":0,\"a\":[{\"STATE.CLOSE\":1}]}", "{\"state\\u002eclose\":0}", "{\"state.close\":0}{}",
            "{\"state.close\":0.0}", "{\"state.close\":-0}", "{\"state.close\":2}", "{\"state.close\":1}", "{\"state.close\":false}" })
            Assert.Throws<InvalidDataException>(() => CloseEdit.Prepare(Encoding.UTF8.GetBytes(data), Key, Binding, CloseMode.Confirm));
    }

    [Fact] public void ReceiptCannotOverrideScopeOrChangedBytes()
    {
        byte[] a = "{\"state.close\":0}"u8.ToArray();
        byte[] b = "{\"state.close\":1}"u8.ToArray();
        var edit = CloseEdit.Prepare(a, Key, Binding, CloseMode.Confirm);
        foreach (byte[] bytes in new[] { a, b })
        {
            foreach (var bad in new[] { edit with { Initial = CloseMode.Direct }, edit with { Before = Binding },
                edit with { After = Binding }, edit with { Key = "other" }, edit with { Binding = new string('B', 64) } })
                Assert.Equal(SettingReturn.Conflict, bad.Inspect(bytes, Key, Binding));
            Assert.Equal(SettingReturn.Conflict, edit.Inspect(bytes.Append((byte)' ').ToArray(), Key, Binding));
            Assert.Equal(SettingReturn.Conflict, edit.Inspect(bytes, "other", Binding));
        }
    }
}

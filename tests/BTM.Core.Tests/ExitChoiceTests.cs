using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace BTM.Core;

public class ExitChoiceTests
{
    private static readonly string Binding = new('A', 64);
    private static readonly string Other = new('9', 64);
    private const string Id = "0123456789abcdef0123456789abcdef";

    private static string Checked(string payload) =>
        payload + ":" + Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(payload)));

    [Fact]
    public void MissingIsFreshOffAndEveryTransitionRotatesGeneration()
    {
        var off = ExitChoice.Read(null, Binding);
        Assert.Equal(ExitMode.Off, off.Mode);
        Assert.NotEqual(off.Generation, ExitChoice.Read(null, Binding).Generation);
        var enabled = off.Change(ExitMode.Enabled, true);
        var paused = enabled.Change(ExitMode.Paused, false);
        var resumed = paused.Change(ExitMode.Enabled, false);
        var revoked = resumed.Change(ExitMode.Off, false);
        var reenabled = revoked.Change(ExitMode.Enabled, true);
        var generations = new HashSet<Guid>();
        foreach (var choice in new[] { off, enabled, paused, resumed, revoked, reenabled, paused.Change(ExitMode.Off, false) })
        {
            Assert.Equal(Binding, choice.Binding);
            Assert.NotEqual(Guid.Empty, choice.Generation);
            Assert.True(generations.Add(choice.Generation));
            var copy = ExitChoice.Read(choice.Encode(), Binding);
            Assert.Equal(choice, copy);
            Assert.Equal(choice.Mode == ExitMode.Enabled, choice.Continues(copy));
            Assert.False(choice.Continues(null));
        }
        Assert.False(enabled.Continues(paused));
        Assert.False(enabled.Continues(resumed));
        Assert.False(enabled.Continues(reenabled));
        Assert.Throws<InvalidOperationException>(() => revoked.Change(ExitMode.Enabled, false));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyListedTransitionsAreAllowed(bool confirmed)
    {
        var off = ExitChoice.Read(null, Binding);
        var enabled = off.Change(ExitMode.Enabled, true);
        var paused = enabled.Change(ExitMode.Paused, false);
        foreach (var choice in new[] { off, enabled, paused })
        {
            Assert.Throws<InvalidOperationException>(() => choice.Change(choice.Mode, confirmed));
            Assert.Throws<InvalidOperationException>(() => choice.Change((ExitMode)99, confirmed));
        }
        Assert.Throws<InvalidOperationException>(() => off.Change(ExitMode.Paused, confirmed));
        Assert.Equal(ExitMode.Paused, enabled.Change(ExitMode.Paused, confirmed).Mode);
        Assert.Equal(ExitMode.Enabled, paused.Change(ExitMode.Enabled, confirmed).Mode);
        Assert.Equal(ExitMode.Off, enabled.Change(ExitMode.Off, confirmed).Mode);
        Assert.Equal(ExitMode.Off, paused.Change(ExitMode.Off, confirmed).Mode);
    }

    [Fact]
    public void SameGenerationAloneCannotContinue()
    {
        var raw = Checked($"EX1:Enabled:{Binding}:{Id}");
        var enabled = ExitChoice.Read(raw, Binding);
        Assert.Equal(raw, enabled.Encode());
        Assert.Throws<InvalidDataException>(() => ExitChoice.Read(raw, Other));
        Assert.False(enabled.Continues(ExitChoice.Read(Checked($"EX1:Enabled:{Other}:{Id}"), Other)));
        var paused = ExitChoice.Read(Checked($"EX1:Paused:{Binding}:{Id}"), Binding);
        Assert.False(enabled.Continues(paused));
        Assert.False(paused.Continues(enabled));
    }

    [Fact]
    public void InvalidBindingFailsEvenWhenMissing()
    {
        foreach (var invalid in new[] { null, "", Binding[1..], Binding + "0", Binding.ToLowerInvariant(),
                     "G" + Binding[1..], "０" + Binding[1..], Binding[1..] + " " })
            Assert.Throws<InvalidDataException>(() => ExitChoice.Read(null, invalid!));
    }

    [Fact]
    public void RejectsCorruptionAndNoncanonicalFieldsEvenWithMatchingChecksum()
    {
        var payload = $"EX1:Off:{Binding}:{Id}";
        var raw = Checked(payload);
        foreach (var invalid in new[] { "", " ", raw[1..], raw[..^1], raw + "\n", " " + raw, raw + ":", payload,
                     raw.Replace(Id, new string('1', 32)), Checked(payload.Replace("EX1", "EX2")),
                     Checked(payload.Replace("Off", "off")), Checked(payload.Replace("Off", "1")),
                     Checked(payload.Replace(Id, Id.ToUpperInvariant())), Checked(payload.Replace(Id, "bad")),
                     Checked(payload.Replace(Id, Guid.Empty.ToString("N"))), Checked(payload + ":") })
            Assert.Throws<InvalidDataException>(() => ExitChoice.Read(invalid, Binding));
    }
}

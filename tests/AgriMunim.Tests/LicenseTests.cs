using System.Text.RegularExpressions;
using AgriMunim.Core.Security;
using Xunit;

namespace AgriMunim.Tests;

public sealed class LicenseTests
{
    private static readonly Regex MachineIdPattern = new("^[0-9A-F]{8}-[0-9A-F]{8}$", RegexOptions.Compiled);
    private static readonly Regex KeyPattern = new("^[0-9A-HJ-NP-TV-Z]{5}-[0-9A-HJ-NP-TV-Z]{5}-[0-9A-HJ-NP-TV-Z]{5}$", RegexOptions.Compiled);

    [Theory]
    [InlineData("11111111-2222-3333-4444-555555555555")]
    [InlineData("any-machine-name")]
    public void Machine_id_is_deterministic_and_formatted(string seed)
    {
        Assert.Equal(License.MachineId(seed), License.MachineId(" " + seed.ToLowerInvariant() + " "));
        Assert.Matches(MachineIdPattern, License.MachineId(seed));
    }

    [Fact]
    public void Key_matches_the_documented_format()
    {
        var key = License.KeyFor(License.MachineId("11111111-2222-3333-4444-555555555555"));
        Assert.Matches(KeyPattern, key);
    }

    [Fact]
    public void Correct_key_validates_and_others_do_not()
    {
        var mine = License.MachineId("11111111-2222-3333-4444-555555555555");
        var other = License.MachineId("99999999-8888-7777-6666-555555555555");
        var key = License.KeyFor(mine);

        Assert.True(License.IsValid(mine, key));
        Assert.False(License.IsValid(other, key), "a key for one machine must not unlock another");
        Assert.False(License.IsValid(mine, key[..^1] + (key[^1] == 'A' ? 'B' : 'A')));
        Assert.False(License.IsValid(mine, null));
        Assert.False(License.IsValid(mine, ""));
    }

    [Fact]
    public void Key_check_tolerates_case_spaces_dashes_and_ambiguous_letters()
    {
        var machineId = License.MachineId("11111111-2222-3333-4444-555555555555");
        var key = License.KeyFor(machineId);

        Assert.True(License.IsValid(machineId, key.ToLowerInvariant()));
        Assert.True(License.IsValid(machineId, key.Replace("-", " ")));
        Assert.True(License.IsValid(machineId, key.Replace("-", "")));

        // "O" is read as 0 and "I"/"L" as 1, so hand-typed lookalikes still validate.
        var lookalike = key.Replace('0', 'O').Replace('1', 'I');
        if (lookalike != key) Assert.True(License.IsValid(machineId, lookalike));
    }

    [Fact]
    public void Key_for_a_machine_cannot_be_guessed_from_a_nearby_machine()
    {
        var baseSeed = "11111111-2222-3333-4444-55555555555";
        var keyA = License.KeyFor(License.MachineId(baseSeed + "0"));
        var keyB = License.KeyFor(License.MachineId(baseSeed + "1"));
        Assert.NotEqual(keyA, keyB);
    }
}

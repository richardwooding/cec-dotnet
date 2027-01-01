namespace CecPlayback.Tests;

public class KeyTests
{
    [Theory]
    [InlineData(CecKey.Select, "Select")]
    [InlineData(CecKey.Up, "Up")]
    [InlineData(CecKey.RootMenu, "RootMenu")]
    [InlineData(CecKey.Digit0, "0")]
    [InlineData(CecKey.Digit9, "9")]
    [InlineData(CecKey.Epg, "EPG")]
    [InlineData(CecKey.SelectBroadcast, "SelectBroadcastType")]
    [InlineData(CecKey.ThreeDMode, "3DMode")]
    [InlineData(CecKey.SelectAvInput, "SelectAVInputFunction")]
    [InlineData(CecKey.Forward, "Forward")]
    [InlineData(CecKey.Back, "Back")]
    public void Names_match_the_go_and_rust_libraries(CecKey key, string name)
    {
        Assert.Equal(name, key.GetName());
        Assert.True(key.IsNamed());
    }

    [Fact]
    public void Libcec_aliases_keep_the_canonical_names()
    {
        Assert.Equal(CecKey.MediaTopMenu, CecKey.TopMenu);
        Assert.Equal(CecKey.MediaContextMenu, CecKey.DvdMenu);
        Assert.Equal("MediaTopMenu", CecKey.TopMenu.GetName());
        Assert.Equal("MediaContextMenu", CecKey.DvdMenu.GetName());
    }

    [Fact]
    public void Unknown_codes_are_preserved()
    {
        var k = (CecKey)0x5b;
        Assert.False(k.IsNamed());
        Assert.Null(k.TryGetName());
        Assert.Equal("Key(0x5b)", k.GetName());
        Assert.Equal(0x5b, (byte)k);
    }

    [Fact]
    public void Every_member_has_a_name_and_names_are_unique()
    {
        // Distinct: TopMenu and DvdMenu are second names for 0x10 and 0x11.
        var keys = Enum.GetValues<CecKey>().Distinct().ToArray();
        Assert.Equal(89, keys.Length); // as in the Go and Rust tables
        Assert.All(keys, k => Assert.NotNull(k.TryGetName()));
        Assert.Equal(keys.Length, keys.Select(k => k.GetName()).Distinct().Count());
    }

    [Fact]
    public void Key_event_formats_with_the_key_name()
    {
        Assert.Equal("Key RootMenu pressed", new CecKeyEvent(CecKey.RootMenu, true).ToString());
        Assert.Equal("Key Key(0x5b) released", new CecKeyEvent((CecKey)0x5b, false).ToString());
        Assert.Equal("Connected", CecEvent.Connected.ToString());
    }
}

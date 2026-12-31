using System.Text;

namespace CecPlayback.Tests;

public class OsdNameTests
{
    [Theory]
    [InlineData("", "")]
    [InlineData("Living room", "Living room")]
    [InlineData("exactly14bytes", "exactly14bytes")]
    [InlineData("fifteen bytes!!", "fifteen bytes!")]
    // ü (2 bytes) at offsets 13-14 would be split: drop it.
    [InlineData("Wohnzimmer Feü", "Wohnzimmer Fe")]
    [InlineData("aääääääää", "aääääää")]
    // The cut falls exactly after a whole multi-byte character: keep it.
    [InlineData("Wohnzimmer Fü!", "Wohnzimmer Fü")]
    [InlineData("ääääääää", "äääääää")]
    // A 4-byte emoji at offsets 12-15.
    [InlineData("Living room 🎬", "Living room ")]
    public void Truncate_cuts_on_a_utf8_boundary(string input, string want)
    {
        var got = OsdNameRules.Truncate(input);
        Assert.Equal(want, got);
        Assert.True(Encoding.UTF8.GetByteCount(got) <= 14);
    }

    public static TheoryData<string, string?, string?, string, bool> Resolutions => new()
    {
        // case, transport name (null: none), option, want, warn
        { "default", null, null, "Linux", false },
        { "option only", null, "Living room", "Living room", false },
        { "transport only", "Kitchen", null, "Kitchen", false },
        { "both equal", "Kitchen", "Kitchen", "Kitchen", false },
        { "equal after truncation", "A very long device name", "A very long device", "A very long de", false },
        { "both differ", "Kitchen", "Living room", "Kitchen", true },
        { "transport name empty", "", "Living room", "Living room", false },
        { "neither", "", "", "Linux", false },
        { "transport name truncated", "Wohnzimmer Feü", null, "Wohnzimmer Fe", false },
    };

    [Theory]
    [MemberData(nameof(Resolutions))]
    public void Device_takes_the_transports_name(string @case, string? transportName, string? option, string want, bool warn)
    {
        var logger = new ListLogger();
        FakeTransport t = transportName is null ? new FakeTransport() : new NamedTransport(transportName);
        var d = new CecDevice(t, new CecDeviceOptions { OsdName = option }, logger);
        Assert.True(want == d.OsdName, $"{@case}: OsdName {d.OsdName}, want {want}");
        var warned = logger.Warnings.Any(w => w.Contains("the TV sees the adapter's", StringComparison.Ordinal));
        Assert.True(warn == warned, $"{@case}: warned {warned}, want {warn}");
    }

    [Fact]
    public void Mismatch_warning_names_both()
    {
        var logger = new ListLogger();
        _ = new CecDevice(new NamedTransport("Kitchen"), new CecDeviceOptions { OsdName = "Living room" }, logger);
        var w = Assert.Single(logger.Warnings);
        Assert.Contains("Kitchen", w, StringComparison.Ordinal);
        Assert.Contains("Living room", w, StringComparison.Ordinal);
    }

    [Fact]
    public void Transport_name_answers_the_query()
    {
        // With a named transport the device's own <Give OSD Name> reply (for
        // transports that pass the query on) uses the transport's name too.
        var t = new NamedTransport("Kitchen") { State = new CecState(new PhysicalAddress(0x1000), LogicalAddress.Playback1) };
        var d = new CecDevice(t);
        d.HandleState(t.State);
        t.Take(); // the connection's <Give System Audio Mode Status>
        d.Handle(CecMessage.Decode([0x04, (byte)Opcode.GiveOsdName]));
        var sent = Assert.Single(t.Take());
        Assert.Equal(new CecMessage(LogicalAddress.Playback1, LogicalAddress.Tv, Opcode.SetOsdName, "Kitchen"u8), sent);
    }

    [Fact]
    public void Truncated_option_answers_the_query()
    {
        var t = new FakeTransport { State = new CecState(new PhysicalAddress(0x1000), LogicalAddress.Playback1) };
        var d = new CecDevice(t, new CecDeviceOptions { OsdName = "Wohnzimmer Feü" });
        d.HandleState(t.State);
        t.Take(); // the connection's <Give System Audio Mode Status>
        d.Handle(CecMessage.Decode([0x04, (byte)Opcode.GiveOsdName]));
        Assert.Equal("Wohnzimmer Fe"u8.ToArray(), Assert.Single(t.Take()).Operands.ToArray());
    }
}

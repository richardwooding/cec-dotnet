namespace CecPlayback.Tests;

public class MessageTests
{
    [Fact]
    public void Encode_decode_round_trip()
    {
        var m = new CecMessage(LogicalAddress.Playback1, LogicalAddress.Broadcast, Opcode.ActiveSource, 0x10, 0x00);
        Assert.Equal(new byte[] { 0x4f, 0x82, 0x10, 0x00 }, m.Encode());
        var back = CecMessage.Decode(m.Encode());
        Assert.Equal(m, back);
        Assert.Equal(m.GetHashCode(), back.GetHashCode());
        Assert.True(back.IsBroadcast);
    }

    [Fact]
    public void Single_byte_frame_is_a_poll()
    {
        var p = CecMessage.Decode([0x04]);
        Assert.True(p.IsPoll);
        Assert.Null(p.Opcode);
        Assert.Equal(LogicalAddress.Tv, p.Initiator);
        Assert.Equal(LogicalAddress.Playback1, p.Destination);
        Assert.Equal(new byte[] { 0x04 }, CecMessage.Poll(LogicalAddress.Tv, LogicalAddress.Playback1).Encode());
    }

    [Fact]
    public void Decode_rejects_empty_and_oversized_frames()
    {
        Assert.Throws<FormatException>(() => CecMessage.Decode([]));
        Assert.Throws<FormatException>(() => CecMessage.Decode(new byte[17]));
        Assert.False(CecMessage.TryDecode(new byte[17], out _));
        Assert.True(CecMessage.TryDecode(new byte[16], out var full));
        Assert.Equal(14, full.Operands.Length);
    }

    [Fact]
    public void Construction_validates_lengths_and_addresses()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new CecMessage(LogicalAddress.Tv, LogicalAddress.Playback1, Opcode.SetOsdName, new byte[15]));
        Assert.Throws<ArgumentOutOfRangeException>(() => new CecMessage((LogicalAddress)16, LogicalAddress.Tv, Opcode.Standby));
        _ = new CecMessage(LogicalAddress.Tv, LogicalAddress.Playback1, Opcode.SetOsdName, new byte[14]);
    }

    [Fact]
    public void Unknown_opcodes_survive_decoding()
    {
        var m = CecMessage.Decode([0x04, 0x33, 0x01]);
        Assert.Equal((Opcode)0x33, m.Opcode);
        Assert.Equal(new byte[] { 0x04, 0x33, 0x01 }, m.Encode());
    }

    [Fact]
    public void ToString_is_readable()
    {
        Assert.Equal("4->F ActiveSource 10 00", new CecMessage(LogicalAddress.Playback1, LogicalAddress.Broadcast, Opcode.ActiveSource, 0x10, 0x00).ToString());
        Assert.Equal("0->4 op=0x33", CecMessage.Decode([0x04, 0x33]).ToString());
        Assert.Equal("0->4 poll", CecMessage.Decode([0x04]).ToString());
    }

    [Fact]
    public void Equality_compares_operands()
    {
        var a = new CecMessage(LogicalAddress.Tv, LogicalAddress.Playback1, Opcode.UserControlPressed, 0x01);
        var b = new CecMessage(LogicalAddress.Tv, LogicalAddress.Playback1, Opcode.UserControlPressed, 0x02);
        Assert.NotEqual(a, b);
        Assert.True(a == new CecMessage(LogicalAddress.Tv, LogicalAddress.Playback1, Opcode.UserControlPressed, 0x01));
        Assert.True(a != b);
    }

    [Theory]
    [InlineData((ushort)0x1200, "1.2.0.0")]
    [InlineData((ushort)0x0000, "0.0.0.0")]
    [InlineData((ushort)0xffff, "f.f.f.f")]
    [InlineData((ushort)0x10a0, "1.0.a.0")]
    public void Physical_address_formats_and_parses(ushort value, string text)
    {
        var p = new PhysicalAddress(value);
        Assert.Equal(text, p.ToString());
        Assert.Equal(text, $"{p}");
        Assert.Equal(p, PhysicalAddress.Parse(text));
    }

    [Fact]
    public void Physical_address_operands()
    {
        Assert.Equal(new byte[] { 0x12, 0x34 }, new PhysicalAddress(0x1234).ToOperands());
        Assert.True(PhysicalAddress.TryRead([0x12, 0x34, 0x56], out var p));
        Assert.Equal(new PhysicalAddress(0x1234), p);
        Assert.False(PhysicalAddress.TryRead([0x12], out _));
        Assert.True(PhysicalAddress.Invalid.IsInvalid);
        Assert.Throws<FormatException>(() => PhysicalAddress.Parse("1.0.0"));
        Assert.Throws<FormatException>(() => PhysicalAddress.Parse("1.0.0.10"));
    }

    [Fact]
    public void State_connected_needs_both_addresses()
    {
        Assert.False(CecState.Disconnected.IsConnected);
        Assert.False(new CecState(new PhysicalAddress(0x1000), LogicalAddress.Unregistered).IsConnected);
        Assert.False(new CecState(PhysicalAddress.Invalid, LogicalAddress.Playback1).IsConnected);
        Assert.True(new CecState(new PhysicalAddress(0x1000), LogicalAddress.Playback1).IsConnected);
    }
}

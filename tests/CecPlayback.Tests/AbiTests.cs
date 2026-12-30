using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CecPlayback.Interop;
using Microsoft.Extensions.Logging.Abstractions;

namespace CecPlayback.Tests;

public class AbiTests
{
    private static int Offset<TStruct, TField>(ref TStruct s, ref TField field)
        where TStruct : struct =>
        (int)Unsafe.ByteOffset(ref Unsafe.As<TStruct, byte>(ref s), ref Unsafe.As<TField, byte>(ref field));

    [Fact]
    public void Struct_sizes_match_the_kernel()
    {
        Assert.Equal(56, Unsafe.SizeOf<CecMsg>());
        Assert.Equal(92, Unsafe.SizeOf<CecLogAddrs>());
        Assert.Equal(80, Unsafe.SizeOf<CecEventRaw>());
        Assert.Equal(8, Unsafe.SizeOf<PollFd>());
        // The marshalled layout agrees (they are blittable).
        Assert.Equal(56, Marshal.SizeOf<CecMsg>());
        Assert.Equal(92, Marshal.SizeOf<CecLogAddrs>());
        Assert.Equal(80, Marshal.SizeOf<CecEventRaw>());
    }

    [Fact]
    public void Field_offsets_match_the_kernel()
    {
        var m = default(CecMsg);
        Assert.Equal(16, Offset(ref m, ref m.Len));
        Assert.Equal(28, Offset(ref m, ref m.Flags));
        Assert.Equal(32, Offset(ref m, ref m.Msg));
        Assert.Equal(48, Offset(ref m, ref m.Reply));
        Assert.Equal(49, Offset(ref m, ref m.RxStatus));
        Assert.Equal(50, Offset(ref m, ref m.TxStatus));
        Assert.Equal(54, Offset(ref m, ref m.TxErrorCnt));

        var la = default(CecLogAddrs);
        Assert.Equal(4, Offset(ref la, ref la.LogAddrMask));
        Assert.Equal(6, Offset(ref la, ref la.CecVersion));
        Assert.Equal(7, Offset(ref la, ref la.NumLogAddrs));
        Assert.Equal(8, Offset(ref la, ref la.VendorId));
        Assert.Equal(12, Offset(ref la, ref la.Flags));
        Assert.Equal(16, Offset(ref la, ref la.OsdName));
        Assert.Equal(31, Offset(ref la, ref la.PrimaryDeviceType));
        Assert.Equal(35, Offset(ref la, ref la.LogAddrType));
        Assert.Equal(39, Offset(ref la, ref la.AllDeviceTypes));
        Assert.Equal(43, Offset(ref la, ref la.Features));

        var ev = default(CecEventRaw);
        Assert.Equal(8, Offset(ref ev, ref ev.Event));
        Assert.Equal(12, Offset(ref ev, ref ev.Flags));
        Assert.Equal(16, Offset(ref ev, ref ev.Raw));
    }

    /// <summary>The values in cec-rs src/sys.rs (and the Go package): asm-generic encoding.</summary>
    [Fact]
    public void Ioctl_numbers_match_the_other_ports()
    {
        Assert.Equal(0x8002_6101u, CecAbi.AdapGPhysAddr);
        Assert.Equal(0x805c_6103u, CecAbi.AdapGLogAddrs);
        Assert.Equal(0xc05c_6104u, CecAbi.AdapSLogAddrs);
        Assert.Equal(0xc038_6105u, CecAbi.Transmit);
        Assert.Equal(0xc038_6106u, CecAbi.Receive);
        Assert.Equal(0xc050_6107u, CecAbi.DqEvent);
        Assert.Equal(0x4004_6109u, CecAbi.SMode);
    }

    [Fact]
    public void Vidioc_s_ctrl_number()
    {
        Assert.Equal(0xc008_561cu, CecAbi.Ioc(CecAbi.IocRead | CecAbi.IocWrite, 'V', 28, 8));
    }

    [Theory]
    [InlineData((byte)0, CecAbi.RxStatusOk, false)] // a frame from the bus
    [InlineData(CecAbi.TxStatusOk, (byte)0, true)] // our transmit, acked
    [InlineData((byte)(0x08 | 0x20), (byte)0, true)] // our transmit, nacked
    [InlineData(CecAbi.TxStatusOk, CecAbi.RxStatusOk, false)] // a reply to a transmit
    public void Transmit_results_are_recognised(byte txStatus, byte rxStatus, bool isResult)
    {
        var cm = new CecMsg { TxStatus = txStatus, RxStatus = rxStatus, Len = 2 };
        cm.Msg[0] = 0x40;
        cm.Msg[1] = (byte)Opcode.Standby;
        Assert.Equal(isResult, cm.IsTransmitResult);
        var parsed = CecAdapter.ParseReceived(cm, NullLogger.Instance);
        Assert.Equal(isResult, parsed is null);
        if (parsed is not null)
        {
            Assert.Equal(new CecMessage(LogicalAddress.Playback1, LogicalAddress.Tv, Opcode.Standby), parsed.Message);
        }
    }

    [Theory]
    [InlineData(0u)]
    [InlineData(17u)]
    public void Received_frames_with_bad_lengths_are_dropped(uint len)
    {
        var cm = new CecMsg { RxStatus = CecAbi.RxStatusOk, Len = len };
        Assert.Null(CecAdapter.ParseReceived(cm, NullLogger.Instance));
    }

    [Fact]
    public void State_change_phys_addr_is_native_byte_order()
    {
        // Laid out as the kernel does: two native-order u16s.
        var ev = default(CecEventRaw);
        var bytes = MemoryMarshal.AsBytes((Span<uint>)ev.Raw);
        MemoryMarshal.Write(bytes, (ushort)0x1200); // phys_addr 1.2.0.0
        MemoryMarshal.Write(bytes[2..], (ushort)0x0010); // log_addr_mask
        Assert.Equal(0x1200, ev.StateChangePhysAddr);
    }

    [Theory]
    [InlineData((short)0, false, false)]
    [InlineData(Libc.PollIn, false, true)]
    [InlineData(Libc.PollPri, true, false)]
    [InlineData((short)(Libc.PollIn | Libc.PollPri), true, true)]
    [InlineData((short)(Libc.PollIn | Libc.PollHup), false, true)] // drain first
    public void Classify_revents(short revents, bool wantEvent, bool wantMessage)
    {
        var (ev, msg) = CecAdapter.ClassifyRevents(revents);
        Assert.Equal(wantEvent, ev);
        Assert.Equal(wantMessage, msg);
    }

    [Theory]
    [InlineData(Libc.PollErr)]
    [InlineData(Libc.PollHup)]
    public void Classify_revents_device_errors(short revents) =>
        Assert.Throws<CecException>(() => CecAdapter.ClassifyRevents(revents));

    [Theory]
    [InlineData(Libc.PollNval)]
    [InlineData((short)(Libc.PollNval | Libc.PollIn))]
    public void Classify_revents_closed_descriptor(short revents) =>
        Assert.Throws<ObjectDisposedException>(() => CecAdapter.ClassifyRevents(revents));

    [Fact]
    public void Playback_log_addrs_request()
    {
        var la = CecLogAddrs.Playback("Living room"u8);
        Assert.Equal(1, la.NumLogAddrs);
        Assert.Equal(CecAbi.CecVersion14, la.CecVersion);
        Assert.Equal(CecAbi.VendorIdNone, la.VendorId);
        Assert.Equal(CecAbi.LogAddrsFlAllowUnregFallback, la.Flags);
        Assert.Equal(new byte[] { 0xff, 0xff, 0xff, 0xff }, ((ReadOnlySpan<byte>)la.LogAddr).ToArray());
        Assert.Equal("Living room\0\0\0\0"u8.ToArray(), ((ReadOnlySpan<byte>)la.OsdName).ToArray());
        Assert.Equal(CecAbi.PrimDevtypePlayback, la.PrimaryDeviceType[0]);
        Assert.Equal(CecAbi.LogAddrTypePlayback, la.LogAddrType[0]);
        Assert.Equal(CecAbi.AllDevtypePlayback, la.AllDeviceTypes[0]);
        Assert.Null(la.Primary);
    }

    [Fact]
    public void Same_configuration_ignores_what_the_kernel_fills_in()
    {
        var want = CecLogAddrs.Playback("Living room"u8);
        var claimed = want;
        claimed.LogAddr[0] = 4;
        claimed.LogAddrMask = 1 << 4;
        Assert.True(claimed.SameConfigurationAs(want));
        Assert.Equal((byte)4, claimed.Primary);

        var renamed = claimed;
        renamed.OsdName[0] = (byte)'l';
        Assert.False(renamed.SameConfigurationAs(want));

        var other = claimed;
        other.LogAddrType[0] = CecAbi.LogAddrTypeTv;
        Assert.False(other.SameConfigurationAs(want));

        Assert.False(default(CecLogAddrs).SameConfigurationAs(want));
        var none = want;
        none.NumLogAddrs = 0;
        Assert.False(none.SameConfigurationAs(none));
    }
}

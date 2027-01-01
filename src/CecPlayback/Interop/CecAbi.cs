using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace CecPlayback.Interop;

// The kernel ABI from include/uapi/linux/cec.h. Plain data, compiled on every
// platform so the layout tests run anywhere; only CecAdapter uses it.

/// <summary>16 bytes inline (<c>__u8 msg[16]</c>, <c>__u8 log_addr_type[4]</c> etc. use smaller ones).</summary>
[InlineArray(16)]
internal struct Bytes16
{
    private byte _element;
}

[InlineArray(15)]
internal struct Bytes15
{
    private byte _element;
}

[InlineArray(4)]
internal struct Bytes4
{
    private byte _element;
}

[InlineArray(48)]
internal struct Bytes48
{
    private byte _element;
}

[InlineArray(16)]
internal struct UInt32x16
{
    private uint _element;
}

/// <summary><c>struct cec_msg</c> (56 bytes: 55 bytes of fields, padded for the 8-byte alignment).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CecMsg
{
    public ulong TxTs;
    public ulong RxTs;
    public uint Len;
    public uint Timeout;
    public uint Sequence;
    public uint Flags;
    public Bytes16 Msg;
    public byte Reply;
    public byte RxStatus;
    public byte TxStatus;
    public byte TxArbLostCnt;
    public byte TxNackCnt;
    public byte TxLowDriveCnt;
    public byte TxErrorCnt;
    // One byte of tail padding follows, added by the sequential layout.

    /// <summary>
    /// Whether this is the result of one of our own transmits rather than a
    /// message from the bus. On a non-blocking fd the kernel queues the
    /// outcome of every <c>CEC_TRANSMIT</c> for <c>CEC_RECEIVE</c> too, with
    /// <c>tx_status</c> set and <c>rx_status</c> zero. A reply to a transmit
    /// that waited for one has <c>rx_status</c> set, so it is not one of these.
    /// </summary>
    public readonly bool IsTransmitResult => TxStatus != 0 && RxStatus == 0;
}

/// <summary><c>struct cec_log_addrs</c> (92 bytes: 91 bytes of fields, padded for the 4-byte alignment).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CecLogAddrs
{
    public Bytes4 LogAddr;
    public ushort LogAddrMask;
    public byte CecVersion;
    public byte NumLogAddrs;
    public uint VendorId;
    public uint Flags;
    public Bytes15 OsdName;
    public Bytes4 PrimaryDeviceType;
    public Bytes4 LogAddrType;
    public Bytes4 AllDeviceTypes;
    public Bytes48 Features;
    // One byte of tail padding follows.

    /// <summary>The first claimed logical address, or null if none is claimed.</summary>
    public readonly byte? Primary =>
        NumLogAddrs > 0 && LogAddr[0] != CecAbi.LogAddrInvalid ? LogAddr[0] : null;

    /// <summary>A request to claim one playback logical address with the given (already truncated) OSD name and vendor ID (none by default).</summary>
    public static CecLogAddrs Playback(ReadOnlySpan<byte> osdName, uint vendorId = CecAbi.VendorIdNone)
    {
        var la = new CecLogAddrs
        {
            CecVersion = CecAbi.CecVersion14,
            NumLogAddrs = 1,
            VendorId = vendorId,
            Flags = CecAbi.LogAddrsFlAllowUnregFallback,
        };
        ((Span<byte>)la.LogAddr).Fill(CecAbi.LogAddrInvalid);
        osdName[..Math.Min(osdName.Length, CecAbi.MaxOsdName)].CopyTo(la.OsdName);
        la.PrimaryDeviceType[0] = CecAbi.PrimDevtypePlayback;
        la.LogAddrType[0] = CecAbi.LogAddrTypePlayback;
        la.AllDeviceTypes[0] = CecAbi.AllDevtypePlayback;
        return la;
    }

    /// <summary>
    /// Whether this configuration, as read back with <c>CEC_ADAP_G_LOG_ADDRS</c>,
    /// is the one <paramref name="want"/> asks for. Compares what was asked for
    /// (version, count, vendor, flags, name, device types, features), not what
    /// the kernel fills in (the claimed addresses and their mask).
    /// </summary>
    public readonly bool SameConfigurationAs(in CecLogAddrs want)
    {
        if (NumLogAddrs == 0)
        {
            return false;
        }
        var self = this;
        var a = MemoryMarshal.AsBytes(new ReadOnlySpan<CecLogAddrs>(in self));
        var b = MemoryMarshal.AsBytes(new ReadOnlySpan<CecLogAddrs>(in want));
        const int ConfigOffset = 6; // cec_version
        return a[ConfigOffset..].SequenceEqual(b[ConfigOffset..]);
    }
}

/// <summary><c>struct cec_event</c>, with the payload union as its <c>raw</c> member (80 bytes).</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct CecEventRaw
{
    public ulong Ts;
    public uint Event;
    public uint Flags;
    public UInt32x16 Raw;

    /// <summary>
    /// <c>state_change.phys_addr</c>: the first <c>__u16</c> of
    /// <c>struct cec_event_state_change { __u16 phys_addr; __u16 log_addr_mask; }</c>,
    /// which the kernel writes in native byte order.
    /// </summary>
    public readonly ushort StateChangePhysAddr
    {
        get
        {
            var raw = Raw;
            ReadOnlySpan<byte> bytes = MemoryMarshal.AsBytes((ReadOnlySpan<uint>)raw);
            return BitConverter.IsLittleEndian
                ? BinaryPrimitives.ReadUInt16LittleEndian(bytes)
                : BinaryPrimitives.ReadUInt16BigEndian(bytes);
        }
    }
}

/// <summary>Constants and ioctl request numbers.</summary>
internal static class CecAbi
{
    public const uint ModeInitiator = 0x1;
    public const uint ModeFollower = 0x1 << 4;

    public const byte LogAddrTypeTv = 0;
    public const byte LogAddrTypePlayback = 3;
    public const byte PrimDevtypeTv = 0;
    public const byte PrimDevtypePlayback = 4;
    public const byte AllDevtypeTv = 0x80;
    public const byte AllDevtypePlayback = 0x10;
    public const byte CecVersion14 = 5;
    public const uint VendorIdNone = 0xffff_ffff;
    public const uint LogAddrsFlAllowUnregFallback = 1 << 0;
    public const byte LogAddrInvalid = 0xff;

    public const byte TxStatusOk = 1 << 0;
    public const byte RxStatusOk = 1 << 0;

    public const uint EventStateChange = 1;
    public const uint EventLostMsgs = 2;

    /// <summary>The longest OSD name CEC carries (<c>osd_name[15]</c> holds 14 bytes and a NUL).</summary>
    public const int MaxOsdName = 14;

    // ioctl request encoding (include/uapi/asm-generic/ioctl.h), used by x86,
    // arm, arm64, riscv64, loongarch64 and s390x. PowerPC and MIPS use other
    // direction bits; CecAdapter.Open refuses to run there.
    private const int NrShift = 0;
    private const int TypeShift = 8;
    private const int SizeShift = 16;
    private const int DirShift = 30;
    public const uint IocWrite = 1;
    public const uint IocRead = 2;

    /// <summary><c>_IOC(dir, type, nr, size)</c>.</summary>
    public static uint Ioc(uint dir, char type, uint nr, int size) =>
        (dir << DirShift) | ((uint)type << TypeShift) | (nr << NrShift) | ((uint)size << SizeShift);

    private static uint Ioc(uint dir, uint nr, int size) => Ioc(dir, 'a', nr, size);

    public static readonly uint AdapGPhysAddr = Ioc(IocRead, 1, sizeof(ushort));
    public static readonly uint AdapGLogAddrs = Ioc(IocRead, 3, Unsafe.SizeOf<CecLogAddrs>());
    public static readonly uint AdapSLogAddrs = Ioc(IocRead | IocWrite, 4, Unsafe.SizeOf<CecLogAddrs>());
    public static readonly uint Transmit = Ioc(IocRead | IocWrite, 5, Unsafe.SizeOf<CecMsg>());
    public static readonly uint Receive = Ioc(IocRead | IocWrite, 6, Unsafe.SizeOf<CecMsg>());
    public static readonly uint DqEvent = Ioc(IocRead | IocWrite, 7, Unsafe.SizeOf<CecEventRaw>());
    public static readonly uint SMode = Ioc(IocWrite, 9, sizeof(uint));
}

using System.Globalization;

namespace CecPlayback;

/// <summary>
/// IEEE OUI vendor IDs, as carried by &lt;Device Vendor ID&gt; and
/// &lt;Vendor Command With ID&gt;: the TV brands whose quirks a
/// <see cref="CecDevice"/> handles (see <see cref="CecDevice.TvVendorId"/>
/// and "TV brands" in the README).
/// </summary>
/// <remarks>
/// The quirks follow libcec's vendor command handlers, trimmed to what a
/// playback device needs. Only Samsung has been tried with a real TV (with
/// the Go library); the others are tested against vivid only.
/// </remarks>
public static class CecVendor
{
    /// <summary>Samsung (Anynet+): 0x0000F0.</summary>
    public const uint Samsung = 0x0000f0;

    /// <summary>Toshiba: 0x000039.</summary>
    public const uint Toshiba = 0x000039;

    /// <summary>Philips: 0x00903E.</summary>
    public const uint Philips = 0x00903e;

    /// <summary>LG (SimpLink): 0x00E091.</summary>
    public const uint LG = 0x00e091;

    /// <summary>Panasonic: 0x008045.</summary>
    public const uint Panasonic = 0x008045;

    /// <summary>
    /// The brand's name (<c>Samsung</c>, <c>LG</c>…) for the IDs above, or
    /// the ID in hex (<c>0x080046</c>) for any other.
    /// </summary>
    public static string GetName(uint vendorId) => vendorId switch
    {
        Samsung => "Samsung",
        Toshiba => "Toshiba",
        Philips => "Philips",
        LG => "LG",
        Panasonic => "Panasonic",
        _ => string.Create(CultureInfo.InvariantCulture, $"0x{vendorId:x6}"),
    };

    /// <summary>
    /// Whether <see cref="CecDeviceOptions.MatchTvVendor"/> claims the TV's
    /// vendor ID for a TV of this vendor: the brands libcec imitates (its LG,
    /// Panasonic, Toshiba and Philips handlers set the vendor ID of the
    /// primary device). libcec does not imitate Samsung, nor does this.
    /// </summary>
    internal static bool IsImitated(uint vendorId) => vendorId is LG or Panasonic or Toshiba or Philips;

    /// <summary>Reads a 3-byte big-endian vendor ID from the start of <paramref name="operands"/>.</summary>
    internal static bool TryRead(ReadOnlySpan<byte> operands, out uint vendorId)
    {
        if (operands.Length < 3)
        {
            vendorId = 0;
            return false;
        }
        vendorId = (uint)operands[0] << 16 | (uint)operands[1] << 8 | operands[2];
        return true;
    }
}

/// <summary>
/// An <see cref="ICecTransport"/> that can re-claim its logical address with
/// another vendor ID, which <see cref="CecDeviceOptions.MatchTvVendor"/>
/// needs. <see cref="CecAdapter"/> implements it; a custom transport without
/// it makes that option log a warning and do nothing.
/// </summary>
public interface ICecVendorIdSetter
{
    /// <summary>
    /// Re-claims the logical address with <paramref name="vendorId"/>, which
    /// the adapter then broadcasts with &lt;Device Vendor ID&gt; and answers
    /// &lt;Give Device Vendor ID&gt; with. The address may be dropped while it
    /// is claimed again; report that as state changes as usual (a
    /// <see cref="CecDevice"/> does not treat them as a disconnect). Setting
    /// the vendor ID the transport already has does nothing.
    /// </summary>
    /// <exception cref="CecException">The re-claim failed.</exception>
    void SetVendorId(uint vendorId);
}

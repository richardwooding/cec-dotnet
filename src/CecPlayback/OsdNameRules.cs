using System.Text;

namespace CecPlayback;

/// <summary>OSD name rules shared by the device and the adapter.</summary>
internal static class OsdNameRules
{
    /// <summary>The longest OSD name CEC carries, in bytes.</summary>
    public const int MaxBytes = 14;

    /// <summary>The OSD name used when none is given.</summary>
    public const string Default = "Linux";

    /// <summary>Cuts <paramref name="name"/> to at most 14 bytes of UTF-8 without splitting a character.</summary>
    public static string Truncate(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return "";
        }
        var bytes = Encoding.UTF8.GetBytes(name);
        if (bytes.Length <= MaxBytes)
        {
            return name;
        }
        var n = MaxBytes;
        while (n > 0 && (bytes[n] & 0xc0) == 0x80)
        {
            n--;
        }
        return Encoding.UTF8.GetString(bytes, 0, n);
    }
}

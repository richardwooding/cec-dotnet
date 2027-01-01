namespace CecPlayback.Tests;

public class PlatformTests
{
    [Fact]
    public void Open_throws_PlatformNotSupportedException_off_Linux()
    {
        if (OperatingSystem.IsLinux())
        {
            Assert.Skip("This is the non-Linux behaviour.");
        }
        var e = Assert.Throws<PlatformNotSupportedException>(() => CecAdapter.Open("/dev/cec0", "Test"));
        Assert.Contains("Linux", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Open_reports_a_missing_node_on_Linux()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("Linux only.");
        }
        Assert.Throws<FileNotFoundException>(() => CecAdapter.Open("/dev/cec-does-not-exist"));
    }

    [Fact]
    public void Open_rejects_a_node_that_is_not_a_cec_adapter_on_Linux()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("Linux only.");
        }
        var e = Assert.Throws<CecException>(() => CecAdapter.Open("/dev/null"));
        Assert.Contains("set mode", e.Message, StringComparison.Ordinal);
        Assert.NotEqual(0, e.Errno);
    }

    [Fact]
    public void ReadPhysicalAddress_throws_PlatformNotSupportedException_off_Linux()
    {
        if (OperatingSystem.IsLinux())
        {
            Assert.Skip("This is the non-Linux behaviour.");
        }
        var e = Assert.Throws<PlatformNotSupportedException>(() => CecAdapter.ReadPhysicalAddress("/dev/cec0"));
        Assert.Contains("Linux", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadPhysicalAddress_rejects_a_null_or_empty_path()
    {
        Assert.Throws<ArgumentNullException>(() => CecAdapter.ReadPhysicalAddress(null!));
        Assert.Throws<ArgumentException>(() => CecAdapter.ReadPhysicalAddress(""));
    }

    [Fact]
    public void ReadPhysicalAddress_reports_a_missing_node_on_Linux()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("Linux only.");
        }
        var e = Assert.Throws<FileNotFoundException>(() => CecAdapter.ReadPhysicalAddress("/dev/cec-does-not-exist"));
        Assert.Equal("/dev/cec-does-not-exist", e.FileName);
        Assert.Contains("cec: open /dev/cec-does-not-exist", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ReadPhysicalAddress_wraps_the_ioctl_error_for_a_node_that_is_not_a_cec_adapter_on_Linux()
    {
        if (!OperatingSystem.IsLinux())
        {
            Assert.Skip("Linux only.");
        }
        var e = Assert.Throws<CecException>(() => CecAdapter.ReadPhysicalAddress("/dev/null"));
        Assert.StartsWith("cec: read physical address: ", e.Message, StringComparison.Ordinal);
        Assert.NotEqual(0, e.Errno);
    }
}

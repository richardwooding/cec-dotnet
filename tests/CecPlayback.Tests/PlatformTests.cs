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
}

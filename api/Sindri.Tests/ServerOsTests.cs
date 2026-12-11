using Sindri.Core.Enums;
using Sindri.Infrastructure.Docker;

namespace Sindri.Tests;

public sealed class ServerOsTests
{
    [Theory]
    [InlineData("ubuntu", "22.04", null, OsCompatibility.Supported)]
    [InlineData("ubuntu", "24.04", null, OsCompatibility.Supported)]
    [InlineData("ubuntu", "20.04", null, OsCompatibility.Untested)]
    [InlineData("ubuntu", "26.04", null, OsCompatibility.Untested)]
    [InlineData("debian", "12", null, OsCompatibility.Supported)]
    [InlineData("debian", "13", null, OsCompatibility.Supported)]
    [InlineData("debian", "11", null, OsCompatibility.Untested)]
    [InlineData("linuxmint", "22", "ubuntu debian", OsCompatibility.Untested)]
    [InlineData("fedora", "40", "rhel fedora", OsCompatibility.Unsupported)]
    [InlineData("rocky", "9.4", "rhel centos fedora", OsCompatibility.Unsupported)]
    [InlineData("almalinux", "9.4", "rhel centos fedora", OsCompatibility.Unsupported)]
    [InlineData(null, null, null, OsCompatibility.Unsupported)]
    public void ClassifiesOsCompatibility(string? id, string? versionId, string? idLike, OsCompatibility expected)
    {
        Assert.Equal(expected, ServerOs.Classify(id, versionId, idLike));
    }

    [Fact]
    public void ParsesDebianOsReleaseAsSupported()
    {
        var info = ServerOs.Parse(
            """
            PRETTY="Debian GNU/Linux 12 (bookworm)"
            ID=debian
            VERSION_ID="12"
            ID_LIKE=
            """);

        Assert.Equal("Debian GNU/Linux 12 (bookworm)", info.Name);
        Assert.Equal(OsCompatibility.Supported, info.Compatibility);
    }

    [Fact]
    public void ParsesDebian13OsReleaseAsSupported()
    {
        var info = ServerOs.Parse(
            """
            PRETTY="Debian GNU/Linux 13 (trixie)"
            ID=debian
            VERSION_ID="13"
            ID_LIKE=
            """);

        Assert.Equal("Debian GNU/Linux 13 (trixie)", info.Name);
        Assert.Equal(OsCompatibility.Supported, info.Compatibility);
    }

    [Fact]
    public void ParsesFedoraOsReleaseAsUnsupported()
    {
        var info = ServerOs.Parse(
            """
            PRETTY="Fedora Linux 40 (Workstation Edition)"
            ID=fedora
            VERSION_ID="40"
            ID_LIKE="rhel fedora"
            """);

        Assert.Equal("Fedora Linux 40 (Workstation Edition)", info.Name);
        Assert.Equal(OsCompatibility.Unsupported, info.Compatibility);
    }
}
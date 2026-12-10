using Sindri.Core.Entities;
using Sindri.Infrastructure.Docker;

namespace Sindri.Tests;

public sealed class ServerMetricsTests
{
    [Fact]
    public async Task ParsesLinuxHostMetricsAndDockerAvailability()
    {
        var ssh = new TestSshRunner
        {
            MetricsOutput = """
                CPU_PERCENT=19.4
                CPU_CORES=8
                LOAD_AVG=0.11 0.06 0.01
                RAM_TOTAL=16000000
                RAM_AVAIL=4000000
                DISK_TOTAL=100000000
                DISK_USED=42000000
                DISK_AVAIL=55000000
                UPTIME=185.97
                DOCKER_INSTALLED=1
                """
        };
        var result = await ServerMetricsCollector.CollectAsync(ssh, new Server(), default);
        Assert.True(result.DockerInstalled);
        Assert.Equal(19.4, result.Metrics.CpuPercent);
        Assert.Equal(8, result.Metrics.CpuCores);
        Assert.Equal("0.11 0.06 0.01", result.Metrics.LoadAverage);
        Assert.Equal(75, result.Metrics.RamPercent);
        Assert.Equal(42, result.Metrics.DiskPercent);
        Assert.Equal(55_000_000, result.Metrics.DiskAvailableBytes);
        Assert.Equal(185, result.Metrics.UptimeSeconds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("banner\r\n cpu_percent = NaN\r\nCPU_CORES=unknown\r\nUPTIME=Infinity\r\n")]
    public async Task MissingAndNonFiniteMetricsUseDefaults(string output)
    {
        var ssh = new TestSshRunner { MetricsOutput = output };
        var result = await ServerMetricsCollector.CollectAsync(ssh, new Server { DockerInstalled = true }, default);
        Assert.True(result.DockerInstalled);
        Assert.Equal(0, result.Metrics.CpuPercent);
        Assert.Equal(1, result.Metrics.CpuCores);
        Assert.Equal(0, result.Metrics.UptimeSeconds);
        Assert.Null(result.Metrics.DiskAvailableBytes);
    }
}

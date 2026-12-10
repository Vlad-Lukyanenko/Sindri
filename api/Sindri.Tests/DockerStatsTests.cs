using System.Text.Json;
using Sindri.Core.Entities;
using Sindri.Core.Models;
using Sindri.Infrastructure.Docker;

namespace Sindri.Tests;

public sealed class DockerStatsTests
{
    [Fact]
    public async Task ParsesRealDockerStatsJsonLines()
    {
        // A local BusyBox sample followed by the nginx example from the Docker CLI docs.
        var ssh = new TestSshRunner
        {
            DockerStatsResult = new(0, """
                {"BlockIO":"0B / 0B","CPUPerc":"0.00%","Container":"60db8eb012f2a376f18a7cc959ca6491241ba502bf24e6b036d1ccd86defcea7","ID":"60db8eb012f2","MemPerc":"0.00%","MemUsage":"692KiB / 31.01GiB","Name":"nifty_turing","NetIO":"0B / 0B","PIDs":"1"}
                {"BlockIO":"0B / 13.3kB","CPUPerc":"0.03%","Container":"nginx","ID":"ed37317fbf42","MemPerc":"0.24%","MemUsage":"2.352MiB / 982.5MiB","Name":"nginx","NetIO":"539kB / 606kB","PIDs":"2"}
                """, "")
        };
        var docker = new DockerCommandService(ssh);
        var stats = await docker.ListContainerStatsAsync(new Server { Username = "ubuntu" }, default);

        Assert.Equal("sudo -n docker stats --no-stream --format '{{json .}}'", Assert.Single(ssh.Commands));
        Assert.Collection(stats, busybox =>
        {
            Assert.Equal("60db8eb012f2", busybox.Id);
            Assert.Equal("nifty_turing", busybox.Name);
            Assert.Equal(0, busybox.CpuPercent);
            Assert.Equal(708_608, busybox.MemoryUsedBytes);
            Assert.Equal(33_296_733_962, busybox.MemoryLimitBytes);
            Assert.Equal(1, busybox.PidCount);
        }, nginx =>
        {
            Assert.Equal("ed37317fbf42", nginx.Id);
            Assert.Equal("nginx", nginx.Name);
            Assert.Equal(0.03, nginx.CpuPercent);
            Assert.Equal(0.24, nginx.MemoryPercent);
            Assert.Equal(2_466_251, nginx.MemoryUsedBytes);
            Assert.Equal(1_030_225_920, nginx.MemoryLimitBytes);
            Assert.Equal(539_000, nginx.NetworkReceivedBytes);
            Assert.Equal(606_000, nginx.NetworkSentBytes);
            Assert.Equal(0, nginx.BlockReadBytes);
            Assert.Equal(13_300, nginx.BlockWrittenBytes);
            Assert.Equal(2, nginx.PidCount);
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n\t\n")]
    public async Task EmptyOutputReturnsNoStats(string output)
    {
        var docker = new DockerCommandService(new TestSshRunner { DockerStatsResult = new(0, output, "") });
        Assert.Empty(await docker.ListContainerStatsAsync(new Server(), default));
    }

    [Fact]
    public async Task SparseAndNonstandardFieldsPreserveAvailableMeasurements()
    {
        var docker = new DockerCommandService(new TestSshRunner
        {
            DockerStatsResult = new(0, """
                null
                {}

                {"name":"worker","cpuperc":" 237.50 % ","memusage":"796 KiB","netio":"-- / 0 B","blockio":"99999999999999PB / 2 MB","pids":"N/A","extra":true}
                {"ID":"abc123","CPUPerc":"NaN%","MemPerc":"Infinity%","MemUsage":"0B / 0B","PIDs":"0"}
                """.ReplaceLineEndings("\r\n"), "")
        });
        var stats = await docker.ListContainerStatsAsync(new Server(), default);

        Assert.Collection(stats, worker =>
        {
            Assert.Equal("worker", worker.Name);
            Assert.Null(worker.Id);
            Assert.Equal(237.5, worker.CpuPercent);
            Assert.Equal(815_104, worker.MemoryUsedBytes);
            Assert.Null(worker.MemoryLimitBytes);
            Assert.Null(worker.MemoryPercent);
            Assert.Null(worker.NetworkReceivedBytes);
            Assert.Equal(0, worker.NetworkSentBytes);
            Assert.Null(worker.BlockReadBytes);
            Assert.Equal(2_000_000, worker.BlockWrittenBytes);
            Assert.Null(worker.PidCount);
        }, stopped =>
        {
            Assert.Equal("abc123", stopped.Id);
            Assert.Null(stopped.CpuPercent);
            Assert.Null(stopped.MemoryPercent);
            Assert.Equal(0, stopped.MemoryUsedBytes);
            Assert.Equal(0, stopped.MemoryLimitBytes);
            Assert.Equal(0, stopped.PidCount);
        });
    }

    [Fact]
    public async Task MalformedJsonIsReportedAsAnError()
    {
        var docker = new DockerCommandService(new TestSshRunner { DockerStatsResult = new(0, "{invalid", "") });
        await Assert.ThrowsAsync<JsonException>(() => docker.ListContainerStatsAsync(new Server(), default));
    }

    [Fact]
    public async Task NonzeroDockerExitIsReportedBeforeParsing()
    {
        var docker = new DockerCommandService(new TestSshRunner { DockerStatsResult = new(1, "{invalid", "Docker daemon unavailable\n") });
        var error = await Assert.ThrowsAsync<InvalidOperationException>(
            () => docker.ListContainerStatsAsync(new Server(), default));
        Assert.Equal("Docker daemon unavailable", error.Message);
    }
}

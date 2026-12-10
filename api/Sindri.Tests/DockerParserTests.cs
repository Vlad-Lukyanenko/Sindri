using System.Text.Json;
using Sindri.Core.Entities;
using Sindri.Infrastructure.Docker;

namespace Sindri.Tests;

public sealed class DockerParserTests
{
    [Fact]
    public async Task ParsesDockerPsJsonLinesWithLabelsIpv6AndMissingFields()
    {
        var ssh = new TestSshRunner
        {
            DockerOutput = """
                {"ID":"707f798eb24c","Names":"sindrilab-panel","Image":"sindri-panel:test","State":"running","Status":"Up 2 hours (healthy)","Ports":"0.0.0.0:8080->8080/tcp, [::]:8080->8080/tcp","CreatedAt":"2026-12-10 14:25:00 +0000 UTC","Labels":"sindri.protected=true,com.docker.compose.project=lab,com.docker.compose.service=panel"}

                null
                {"id":"be2ad729bf79","names":"worker-1","image":"busybox:1","state":"exited","ports":null,"labels":"sindri.app=jobs,sindri.role=worker"}
                """.ReplaceLineEndings("\r\n")
        };
        var containers = await new DockerCommandService(ssh).ListContainersAsync(new Server(), default);
        Assert.Collection(containers, panel =>
        {
            Assert.True(panel.IsProtected);
            Assert.Equal("lab", panel.ComposeProject);
            Assert.Equal("panel", panel.ComposeService);
            Assert.Contains("[::]:8080", panel.Ports);
            Assert.Equal("Up 2 hours (healthy)", panel.Status);
        }, worker =>
        {
            Assert.Equal("be2ad729bf79", worker.Id);
            Assert.False(worker.IsProtected);
            Assert.Equal("jobs", worker.AppName);
            Assert.Equal("worker", worker.AppRole);
            Assert.Empty(worker.Ports);
            Assert.Empty(worker.CreatedAt);
        });
    }

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n\t\n")]
    public async Task EmptyDockerPsOutputReturnsNoContainers(string output)
    {
        var docker = new DockerCommandService(new TestSshRunner { DockerOutput = output });
        Assert.Empty(await docker.ListContainersAsync(new Server(), default));
    }

    [Fact]
    public async Task MalformedDockerPsOutputIsReportedAsAnError()
    {
        var docker = new DockerCommandService(new TestSshRunner { DockerOutput = "unexpected docker output" });
        await Assert.ThrowsAsync<JsonException>(() => docker.ListContainersAsync(new Server(), default));
    }
}

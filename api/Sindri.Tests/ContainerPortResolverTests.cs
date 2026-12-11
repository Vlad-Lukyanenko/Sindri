using Sindri.Core.Entities;
using Sindri.Infrastructure.Docker;

namespace Sindri.Tests;

public class ContainerPortResolverTests
{
    [Fact]
    public void ParseExposedPorts_ReturnsFirstTcpPort()
    {
        Assert.Equal(80, ContainerPortResolver.ParseExposedPorts("{\"53/udp\":{},\"80/tcp\":{}}"));
        Assert.Null(ContainerPortResolver.ParseExposedPorts("null"));
        Assert.Null(ContainerPortResolver.ParseExposedPorts(""));
    }

    [Fact]
    public void ParseDockerfileExpose_FindsPort() =>
        Assert.Equal(3000, ContainerPortResolver.ParseDockerfileExpose("FROM node\nEXPOSE 3000/tcp 9229\n"));

    [Theory]
    [InlineData(5000, 80, 5000)]
    [InlineData(null, 80, 80)]
    [InlineData(null, null, 8080)]
    public void Resolve_PrefersExplicitThenDetectedThenDefault(int? explicitPort, int? detected, int expected) =>
        Assert.Equal(expected, ContainerPortResolver.Resolve(explicitPort, detected));

    [Fact]
    public void GenerateAppCompose_UsesResolvedPortInCaddyLabel()
    {
        var app = new WebApp { Name = "demo", DockerfilePath = "Dockerfile", Domain = "demo.example.com", InternalPort = 3000 };
        Assert.Contains("{{upstreams 3000}}", AppComposeGenerator.GenerateAppCompose(app));
    }
}

using Sindri.Infrastructure.Docker;

namespace Sindri.Tests;

public sealed class PanelDeploymentTests
{
    [Fact]
    public void BaseComposeCannotReplacePanelOnCaddyNetwork()
    {
        const string compose = """
            {
              "services": { "sindrilab": { "networks": { "default": null } } },
              "networks": { "default": { "name": "sindrilab_default" } }
            }
            """;

        var error = Assert.Throws<PanelDeploymentException>(() =>
            PanelDeployment.ValidateRouting(compose, "panel.example.test", preserveNetwork: true, preserveLabel: true));
        Assert.Contains("disconnect the panel from the Caddy network", error.Message);
        Assert.True(error.InvalidSource);
    }

    [Theory]
    [InlineData(true, "panel.example.test", "{{upstreams 8080}}", true)]
    [InlineData(true, "another.example.test", "{{upstreams 8080}}", false)]
    [InlineData(true, "panel.example.test", null, false)]
    [InlineData(true, null, "{{upstreams 8080}}", false)]
    [InlineData(false, null, null, true)]
    public void CandidatePreservesManagedRouteOrStandaloneProxy(
        bool preserveLabel, string? label, string? upstream, bool valid)
    {
        var compose = System.Text.Json.JsonSerializer.Serialize(new
        {
            services = new
            {
                sindrilab = new
                {
                    labels = new Dictionary<string, string?> { ["caddy"] = label, ["caddy.reverse_proxy"] = upstream },
                    networks = new { edge = (object?)null }
                }
            },
            networks = new { edge = new { name = "devopstools-net", external = true } }
        });

        var error = Record.Exception(() =>
            PanelDeployment.ValidateRouting(compose, "panel.example.test", preserveNetwork: true, preserveLabel));
        if (valid)
            Assert.Null(error);
        else
            Assert.Contains("remove the panel's Caddy route", Assert.IsType<PanelDeploymentException>(error).Message);
    }
}

using Sindri.Infrastructure.Docker;
using Sindri.Infrastructure.Email;

namespace Sindri.Tests;

public sealed class PanelDeploymentEnvTests
{
    private static readonly SmtpOptions EmptySmtp = new();

    [Fact]
    public void GeneratePostgresPasswordIsHexSafeForEnvAndConnectionString()
    {
        var password = PanelDeployment.GeneratePostgresPassword();

        Assert.NotEmpty(password);
        Assert.Equal(48, password.Length); // 24 bytes -> 48 hex chars
        Assert.All(password, c => Assert.True(Uri.IsHexDigit(c) && !char.IsUpper(c),
            $"unexpected char '{c}' in password"));
        Assert.DoesNotContain(';', password);
        Assert.DoesNotContain('=', password);
        Assert.DoesNotContain('$', password);
        Assert.DoesNotContain('\'', password);
        Assert.DoesNotContain('"', password);
    }

    [Fact]
    public void TemplateContainsPostgresDefaultsButNoPasswordOrConnectionString()
    {
        var template = PanelDeployment.BuildTemplateEnvContent("panel.example.test", "https://panel.example.test", EmptySmtp);

        Assert.Contains("POSTGRES_DB=sindri\n", template);
        Assert.Contains("POSTGRES_USER=sindri\n", template);
        Assert.DoesNotContain("POSTGRES_PASSWORD=", template);
        Assert.DoesNotContain("ConnectionStrings__DefaultConnection=", template);
    }

    [Fact]
    public void MergePreservesExistingPasswordAndUserValues()
    {
        var existing = $"SINDRI_DOMAIN=panel.example.test\nPOSTGRES_PASSWORD=my-custom-pass\nMY_CUSTOM=x\n";
        var template = PanelDeployment.BuildTemplateEnvContent("panel.example.test", "https://panel.example.test", EmptySmtp);

        var (content, generatedPassword) = PanelDeployment.MergePanelEnv(existing, template);

        Assert.Null(generatedPassword);
        Assert.Contains("POSTGRES_PASSWORD=my-custom-pass\n", content);
        Assert.Contains("MY_CUSTOM=x\n", content);
        // Only missing defaults are appended; no duplicate POSTGRES_PASSWORD.
        Assert.Equal(1, content.Split('\n').Count(line => line.StartsWith("POSTGRES_PASSWORD=", StringComparison.Ordinal)));
    }

    [Fact]
    public void MergeGeneratesPasswordWhenMissing()
    {
        var existing = "SINDRI_DOMAIN=panel.example.test\nSINDRI_PUBLIC_URL=https://panel.example.test\n";
        var template = PanelDeployment.BuildTemplateEnvContent("panel.example.test", "https://panel.example.test", EmptySmtp);

        var (content, generatedPassword) = PanelDeployment.MergePanelEnv(existing, template);

        Assert.NotNull(generatedPassword);
        Assert.Contains($"POSTGRES_PASSWORD={generatedPassword}\n", content);
        Assert.Contains("POSTGRES_DB=sindri\n", content);
        Assert.Contains("POSTGRES_USER=sindri\n", content);
    }

    [Fact]
    public void MergeAppendsNewTemplateKeysWithoutDuplicatingExisting()
    {
        // Simulate a newly-introduced SMTP_HOST the old .env lacks; existing keys kept.
        var smtp = new SmtpOptions { Host = "smtp.example.test", Port = 587, UseSsl = true, FromEmail = "panel@example.test" };
        var existing = $"SINDRI_DOMAIN=panel.example.test\nPOSTGRES_PASSWORD=keep-me\n";
        var template = PanelDeployment.BuildTemplateEnvContent("panel.example.test", "https://panel.example.test", smtp);

        var (content, _) = PanelDeployment.MergePanelEnv(existing, template);

        Assert.Contains("POSTGRES_PASSWORD=keep-me\n", content);
        Assert.Contains("SMTP_HOST=smtp.example.test\n", content);
        Assert.Equal(1, content.Split('\n').Count(line => line.StartsWith("SMTP_HOST=", StringComparison.Ordinal)));
    }

    [Fact]
    public void MergeLeavesEmptyPasswordReplacedByFreshOne()
    {
        var existing = "POSTGRES_PASSWORD=\nSINDRI_DOMAIN=panel.example.test\n";
        var template = PanelDeployment.BuildTemplateEnvContent("panel.example.test", "https://panel.example.test", EmptySmtp);

        var (content, generatedPassword) = PanelDeployment.MergePanelEnv(existing, template);

        Assert.NotNull(generatedPassword);
        Assert.Contains($"POSTGRES_PASSWORD={generatedPassword}\n", content);
    }
}

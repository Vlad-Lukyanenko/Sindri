using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DevOpsTools.Api.Features.Apps;

internal sealed record AppImageRegistry(string Host, string Repository, string Tag)
{
    internal static readonly Regex DigestPattern = new(@"\Asha256:[a-f0-9]{64}\z", RegexOptions.CultureInvariant);

    private const string ManifestTypes =
        "application/vnd.oci.image.index.v1+json, application/vnd.docker.distribution.manifest.list.v2+json, " +
        "application/vnd.oci.image.manifest.v1+json, application/vnd.docker.distribution.manifest.v2+json";

    public static AppImageRegistry? Parse(string reference)
    {
        if (reference.Contains('@'))
            return null;

        var slash = reference.IndexOf('/');
        var firstPart = slash < 0 ? "" : reference[..slash];
        var hasRegistry = firstPart.Contains('.') || firstPart.Contains(':') || firstPart == "localhost";
        var host = hasRegistry ? firstPart : "docker.io";
        host = host switch
        {
            "docker.io" or "index.docker.io" or "registry-1.docker.io" => "registry-1.docker.io",
            "ghcr.io" => "ghcr.io",
            _ => null
        };
        if (host is null)
            return null;

        var name = hasRegistry ? reference[(slash + 1)..] : reference;
        var colon = name.LastIndexOf(':');
        var tag = colon < 0 ? "latest" : name[(colon + 1)..];
        var repository = colon < 0 ? name : name[..colon];
        if (!Regex.IsMatch(repository, @"\A[a-z0-9]+(?:[._-]+[a-z0-9]+)*(?:/[a-z0-9]+(?:[._-]+[a-z0-9]+)*)*\z") ||
            !Regex.IsMatch(tag, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]{0,127}\z"))
            return null;

        if (host == "registry-1.docker.io" && !repository.Contains('/'))
            repository = "library/" + repository;

        return new AppImageRegistry(host, repository, tag);
    }

    public async Task<string> GetDigestAsync(HttpClient client, CancellationToken ct)
    {
        var scope = Uri.EscapeDataString($"repository:{Repository}:pull");
        var tokenUrl = Host == "ghcr.io"
            ? $"https://ghcr.io/token?service=ghcr.io&scope={scope}"
            : $"https://auth.docker.io/token?service=registry.docker.io&scope={scope}";

        using var tokenResponse = await client.GetAsync(tokenUrl, ct);
        tokenResponse.EnsureSuccessStatusCode();
        using var tokenJson = JsonDocument.Parse(await tokenResponse.Content.ReadAsStringAsync(ct));
        if ((!tokenJson.RootElement.TryGetProperty("token", out var value) &&
             !tokenJson.RootElement.TryGetProperty("access_token", out value)) ||
            value.ValueKind != JsonValueKind.String || value.GetString() is not { Length: > 0 } token)
            throw new InvalidOperationException("The registry did not return an anonymous access token.");

        using var request = new HttpRequestMessage(HttpMethod.Head, $"https://{Host}/v2/{Repository}/manifests/{Tag}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.ParseAdd(ManifestTypes);

        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        if (response.Headers.TryGetValues("Docker-Content-Digest", out var values) &&
            values.FirstOrDefault() is { } digest && DigestPattern.IsMatch(digest))
            return digest;

        throw new InvalidOperationException("The registry did not return a SHA-256 manifest digest.");
    }
}

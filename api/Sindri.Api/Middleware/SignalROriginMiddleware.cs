namespace DevOpsTools.Api.Middleware;

/// <summary>
/// Rejects cross-site WebSocket / SignalR handshakes on <c>/hubs/*</c> whose <c>Origin</c>
/// header does not match the panel host, configured <c>App:PublicBaseUrl</c>, or
/// development Vite origins.
/// </summary>
public sealed class SignalROriginMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(
        HttpContext context,
        IConfiguration configuration,
        IWebHostEnvironment environment)
    {
        if (context.Request.Path.StartsWithSegments("/hubs", StringComparison.OrdinalIgnoreCase)
            && context.Request.Headers.TryGetValue("Origin", out var originHeader))
        {
            var rawOrigin = originHeader.ToString().Trim();
            if (!string.IsNullOrEmpty(rawOrigin) && !IsAllowedOrigin(rawOrigin, context.Request, configuration, environment))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                await context.Response.WriteAsJsonAsync(new
                {
                    error = "Cross-origin SignalR connection rejected."
                });
                return;
            }
        }

        await next(context);
    }

    private static bool IsAllowedOrigin(
        string rawOrigin,
        HttpRequest request,
        IConfiguration configuration,
        IWebHostEnvironment environment)
    {
        if (!Uri.TryCreate(rawOrigin, UriKind.Absolute, out var originUri)
            || (originUri.Scheme != Uri.UriSchemeHttp && originUri.Scheme != Uri.UriSchemeHttps))
        {
            return false;
        }

        if (request.Host.HasValue
            && Uri.TryCreate($"{request.Scheme}://{request.Host.Value}", UriKind.Absolute, out var requestOrigin)
            && SameOrigin(originUri, requestOrigin))
        {
            return true;
        }

        var publicUrl = configuration["App:PublicBaseUrl"] ?? configuration["SINDRI_PUBLIC_URL"];
        if (!string.IsNullOrWhiteSpace(publicUrl)
            && Uri.TryCreate(publicUrl.Trim(), UriKind.Absolute, out var configuredOrigin)
            && SameOrigin(originUri, configuredOrigin))
        {
            return true;
        }

        if (environment.IsDevelopment())
        {
            if (SameOrigin(originUri, new Uri("http://localhost:5173"))
                || SameOrigin(originUri, new Uri("http://127.0.0.1:5173")))
            {
                return true;
            }
        }

        return false;
    }

    private static bool SameOrigin(Uri a, Uri b) =>
        string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.Host, b.Host, StringComparison.OrdinalIgnoreCase)
        && a.Port == b.Port;
}

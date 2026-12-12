using Microsoft.AspNetCore.Antiforgery;

namespace DevOpsTools.Api.Middleware;

/// <summary>
/// Validates <c>X-CSRF-TOKEN</c> against the <c>sindri.csrf</c> cookie on authenticated
/// mutating <c>/api/*</c> requests.
/// </summary>
public sealed class CsrfProtectionMiddleware(RequestDelegate next)
{
    public async Task InvokeAsync(HttpContext context, IAntiforgery antiforgery)
    {
        var method = context.Request.Method;
        var isMutating = HttpMethods.IsPost(method)
            || HttpMethods.IsPut(method)
            || HttpMethods.IsPatch(method)
            || HttpMethods.IsDelete(method);

        if (isMutating
            && context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
            && context.User.Identity?.IsAuthenticated == true)
        {
            try
            {
                await antiforgery.ValidateRequestAsync(context);
            }
            catch (AntiforgeryValidationException)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                await context.Response.WriteAsJsonAsync(new
                {
                    code = "CSRF_INVALID",
                    error = "Invalid or missing CSRF token."
                });
                return;
            }
        }

        await next(context);
    }
}

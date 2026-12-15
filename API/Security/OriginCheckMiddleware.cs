using API.Common;
using API.Configuration;
using Microsoft.Extensions.Options;

namespace API.Security;

/// <summary>
/// CSRF protection for cookie auth, on top of the cookie's SameSite=Strict. Browsers attach an Origin header to
/// every state-changing request and WebSocket handshake, and a page can't forge it, so anything that doesn't
/// come from our own frontend is refused. WebSockets need this most: CORS doesn't apply to them.
/// </summary>
public sealed class OriginCheckMiddleware(RequestDelegate next, IOptions<FrontendOptions> options, ILogger<OriginCheckMiddleware> logger)
{
    private readonly HashSet<string> _allowed =
        options.Value.GetOrigins().Select(o => o.TrimEnd('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        var readOnly = HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || HttpMethods.IsOptions(request.Method);
        var webSocket = string.Equals(request.Headers.Upgrade, "websocket", StringComparison.OrdinalIgnoreCase);

        if ((readOnly && !webSocket) || _allowed.Contains(request.Headers.Origin.ToString()))
        {
            return next(context);
        }

        logger.LogWarning("Refused {Method} {Path}: origin not allowed", request.Method, request.Path);
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return context.Response.WriteAsJsonAsync(Response<string>.Failure("Request origin not allowed."));
    }
}

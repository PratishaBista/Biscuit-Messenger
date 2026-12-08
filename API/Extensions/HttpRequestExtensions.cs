namespace API.Extensions;

public static class HttpRequestExtensions
{
    /// <summary>Scheme and host the client used to reach the API. Behind a reverse proxy this needs forwarded-headers middleware.</summary>
    public static string GetPublicBaseUrl(this HttpRequest request) => $"{request.Scheme}://{request.Host}";
}

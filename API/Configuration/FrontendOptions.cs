namespace API.Configuration;

/// <summary>
/// Where the site is opened in the browser, bound from "Frontend" (env: Frontend__Origin). Comma-separated for several.
/// Requests from other origins are refused, and links in emails point to the first one.
/// </summary>
public sealed class FrontendOptions
{
    public const string SectionName = "Frontend";

    public string Origin { get; set; } = string.Empty;

    public string[] GetOrigins() =>
        Origin.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

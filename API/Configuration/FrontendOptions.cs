namespace API.Configuration;

/// <summary>Browser origins allowed by CORS, bound from "Frontend" (env: Frontend__Origin). Comma-separated for several.</summary>
public sealed class FrontendOptions
{
    public const string SectionName = "Frontend";

    public string Origin { get; set; } = string.Empty;

    public string[] GetOrigins() =>
        Origin.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

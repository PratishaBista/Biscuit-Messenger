namespace API.Configuration;

/// <summary>File storage settings, bound from "Storage" (env: Storage__LocalPath).</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    /// <summary>Directory for uploaded files. Relative paths resolve against the content root. Mount as a volume in containers.</summary>
    public string LocalPath { get; set; } = "uploads";

    /// <summary>URL path the files are served under.</summary>
    public string RequestPath { get; set; } = "/uploads";
}

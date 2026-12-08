using API.Configuration;
using Microsoft.Extensions.Options;

namespace API.Services.Storage;

public sealed class LocalFileStorage : IFileStorage
{
    private readonly string _requestPath;

    public LocalFileStorage(IOptions<StorageOptions> options, IWebHostEnvironment env)
    {
        RootPath = ResolveRoot(options.Value, env);
        _requestPath = options.Value.RequestPath.TrimEnd('/');
        Directory.CreateDirectory(RootPath);
    }

    public string RootPath { get; }

    public static string ResolveRoot(StorageOptions options, IWebHostEnvironment env) =>
        Path.GetFullPath(Path.IsPathRooted(options.LocalPath)
            ? options.LocalPath
            : Path.Combine(env.ContentRootPath, options.LocalPath));

    public async Task<string> SaveAsync(Stream content, string extension, CancellationToken ct = default)
    {
        // The name is generated server-side; the client-supplied file name is never used.
        var fileName = $"{Guid.NewGuid():N}{extension}";
        var path = Path.Combine(RootPath, fileName);

        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await content.CopyToAsync(file, ct);

        return $"{_requestPath}/{fileName}";
    }
}

namespace API.Services.Storage;

/// <summary>Stores user-uploaded files. Implementations: local disk now, object storage later (ADR-0006).</summary>
public interface IFileStorage
{
    /// <summary>Saves the content under a server-generated name and returns its relative public path, e.g. "/uploads/abc.png".</summary>
    Task<string> SaveAsync(Stream content, string extension, CancellationToken ct = default);
}

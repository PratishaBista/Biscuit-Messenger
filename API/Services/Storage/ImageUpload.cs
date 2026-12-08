namespace API.Services.Storage;

/// <summary>Validates image uploads by size and by file signature ("magic bytes"), not by the client's name or Content-Type.</summary>
public static class ImageUpload
{
    public const long MaxBytes = 2 * 1024 * 1024;

    /// <summary>Returns the canonical extension for a supported image (.jpg, .png, .webp), or null if unsupported.</summary>
    public static async Task<string?> DetectExtensionAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[12];
        var read = await stream.ReadAtLeastAsync(header, header.Length, throwOnEndOfStream: false, ct);
        stream.Position = 0;
        if (read < header.Length) return null;

        if (header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF) return ".jpg";

        if (header.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A })) return ".png";

        if (header.AsSpan(0, 4).SequenceEqual("RIFF"u8) && header.AsSpan(8, 4).SequenceEqual("WEBP"u8)) return ".webp";

        return null;
    }
}

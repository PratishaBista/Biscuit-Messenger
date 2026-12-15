using API.Services.Storage;

namespace API.Tests.Unit;

public sealed class ImageUploadTests
{
    [Theory]
    [InlineData("FFD8FFE000104A4649460001", ".jpg")]
    [InlineData("89504E470D0A1A0A0000000D", ".png")]
    [InlineData("524946460000000057454250", ".webp")]
    [InlineData("524946460000000057415645", null)] // RIFF, but a WAV file
    [InlineData("474946383961010001000000", null)] // GIF
    [InlineData("3C73766720786D6C6E733D22", null)] // SVG can carry scripts
    [InlineData("FFD8FF", null)]                   // too short
    public async Task Detects_the_type_from_the_content(string hex, string? expected)
    {
        using var stream = new MemoryStream(Convert.FromHexString(hex));
        Assert.Equal(expected, await ImageUpload.DetectExtensionAsync(stream, TestContext.Current.CancellationToken));
        Assert.Equal(0, stream.Position); // rewound, so the whole file is saved
    }
}

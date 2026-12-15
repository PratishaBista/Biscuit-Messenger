using System.Buffers.Text;
using System.Text;
using API.Common;

namespace API.Tests.Unit;

public sealed class MessageCursorTests
{
    private static string Encode(string text) => Base64Url.EncodeToString(Encoding.UTF8.GetBytes(text));

    [Fact]
    public void Round_trips_without_losing_precision()
    {
        var cursor = new MessageCursor(new DateTime(2026, 12, 15, 10, 30, 0, DateTimeKind.Utc).AddTicks(1_234_560), 42);

        Assert.True(MessageCursor.TryDecode(cursor.Encode(), out var decoded));
        Assert.Equal(cursor, decoded);
        Assert.Equal(DateTimeKind.Utc, decoded.CreatedDate.Kind); // Npgsql rejects anything else for timestamptz
    }

    public static TheoryData<string> Malformed => new()
    {
        "",
        "not base64!",
        new string('a', 65),
        Encode("123"),
        Encode("1.2.3"),
        Encode("abc.1"),
        Encode("-1.1"),
        Encode("1.-1"),
        Encode($"{long.MaxValue}.1"),
        Encode("1.99999999999"),
    };

    [Theory]
    [InlineData(null)]
    [MemberData(nameof(Malformed))]
    public void Rejects_malformed_input_without_throwing(string? value) =>
        Assert.False(MessageCursor.TryDecode(value, out _));
}

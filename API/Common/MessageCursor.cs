using System.Buffers.Text;
using System.Globalization;
using System.Text;

namespace API.Common;

/// <summary>
/// Keyset position in a conversation: the (CreatedDate, Id) of the oldest message a client holds
/// (ADR-0005). Sent to clients as an opaque base64url string; clients must not parse it.
/// </summary>
public readonly record struct MessageCursor(DateTime CreatedDate, int Id)
{
    public string Encode() =>
        Base64Url.EncodeToString(Encoding.UTF8.GetBytes(
            string.Create(CultureInfo.InvariantCulture, $"{CreatedDate.Ticks}.{Id}")));

    public static bool TryDecode(string? value, out MessageCursor cursor)
    {
        cursor = default;
        if (string.IsNullOrEmpty(value) || value.Length > 64) return false;

        string text;
        try
        {
            text = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(value));
        }
        catch (FormatException)
        {
            return false;
        }

        var parts = text.Split('.');
        if (parts.Length != 2
            || !long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var ticks)
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            || ticks > DateTime.MaxValue.Ticks)
        {
            return false;
        }

        cursor = new MessageCursor(new DateTime(ticks, DateTimeKind.Utc), id);
        return true;
    }
}

namespace API.Models;

/// <summary>
/// One login on one browser. The cookie only refers to this row, so deleting it logs that browser out at once,
/// even if the cookie was copied.
/// </summary>
public class UserSession
{
    public Guid Id { get; set; }
    public required string UserId { get; set; }
    public DateTime CreatedDate { get; set; }
    public DateTime ExpiresDate { get; set; }

    public AppUser User { get; set; } = null!;
}

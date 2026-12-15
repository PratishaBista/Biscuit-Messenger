namespace API.Models;

/// <summary><see cref="BlockerId"/> blocked <see cref="BlockedId"/>. While it exists, contact is cut in both directions.</summary>
public class UserBlock
{
    public required string BlockerId { get; set; }
    public required string BlockedId { get; set; }
    public DateTime CreatedDate { get; set; }

    public AppUser Blocker { get; set; } = null!;
    public AppUser Blocked { get; set; } = null!;
}

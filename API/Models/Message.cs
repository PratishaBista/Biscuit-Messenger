namespace API.Models;

public class Message
{
    public const int MaxContentLength = 4000;

    public int Id { get; set; }
    public required string SenderId { get; set; }
    public required string ReceiverId { get; set; }
    public required string Content { get; set; }

    /// <summary>Always UTC (maps to PostgreSQL timestamptz).</summary>
    public DateTime CreatedDate { get; set; }
    public bool IsRead { get; set; }

    public AppUser Sender { get; set; } = null!;
    public AppUser Receiver { get; set; } = null!;
}

using API.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace API.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Message> Messages => Set<Message>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(user =>
        {
            user.Property(u => u.FullName).HasMaxLength(100);
            user.Property(u => u.ProfileImage).HasMaxLength(300);
        });

        builder.Entity<Message>(message =>
        {
            message.Property(m => m.Content).HasMaxLength(Message.MaxContentLength);

            // Deleting a user must not silently cascade-delete the other party's conversation history.
            message.HasOne(m => m.Sender).WithMany().HasForeignKey(m => m.SenderId).OnDelete(DeleteBehavior.Restrict);
            message.HasOne(m => m.Receiver).WithMany().HasForeignKey(m => m.ReceiverId).OnDelete(DeleteBehavior.Restrict);

            // Conversation history lookups (both directions of a pair, newest first).
            message.HasIndex(m => new { m.SenderId, m.ReceiverId, m.CreatedDate });
            // Unread counts per recipient.
            message.HasIndex(m => new { m.ReceiverId, m.IsRead });
        });
    }
}

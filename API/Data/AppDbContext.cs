using API.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace API.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityDbContext<AppUser>(options)
{
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<UserSession> Sessions => Set<UserSession>();
    public DbSet<UserBlock> Blocks => Set<UserBlock>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>(user =>
        {
            user.Property(u => u.ProfileImage).HasMaxLength(300);

            // Identity checks this too, but two sign-ups at the same moment would both pass that check.
            user.HasIndex(u => u.NormalizedEmail).HasDatabaseName("EmailIndex").IsUnique();
        });

        builder.Entity<UserSession>(session =>
        {
            session.HasOne(s => s.User).WithMany().HasForeignKey(s => s.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<UserBlock>(block =>
        {
            block.HasKey(b => new { b.BlockerId, b.BlockedId });
            block.HasIndex(b => b.BlockedId);
            block.HasOne(b => b.Blocker).WithMany().HasForeignKey(b => b.BlockerId).OnDelete(DeleteBehavior.Cascade);
            block.HasOne(b => b.Blocked).WithMany().HasForeignKey(b => b.BlockedId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<Message>(message =>
        {
            message.Property(m => m.Content).HasMaxLength(Message.MaxContentLength);

            // Deleting a user must not silently cascade-delete the other party's conversation history.
            message.HasOne(m => m.Sender).WithMany().HasForeignKey(m => m.SenderId).OnDelete(DeleteBehavior.Restrict);
            message.HasOne(m => m.Receiver).WithMany().HasForeignKey(m => m.ReceiverId).OnDelete(DeleteBehavior.Restrict);

            // Conversation history: keyset pagination over (CreatedDate, Id) within each direction of a pair (ADR-0005).
            message.HasIndex(m => new { m.SenderId, m.ReceiverId, m.CreatedDate, m.Id });

            // Idempotent sends: one stored message per client-generated id and sender.
            // The default only backfills rows that existed before the column; new rows always carry the client's id.
            message.Property(m => m.ClientMessageId).HasDefaultValueSql("gen_random_uuid()");
            message.HasIndex(m => new { m.SenderId, m.ClientMessageId }).IsUnique();
            // Unread counts per recipient.
            message.HasIndex(m => new { m.ReceiverId, m.IsRead });
        });
    }
}

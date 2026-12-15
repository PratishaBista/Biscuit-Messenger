using API.Data;
using Microsoft.EntityFrameworkCore;

namespace API.Services.Blocks;

public enum BlockState
{
    None,
    /// <summary>The user asking blocked the other one (who may have blocked them too).</summary>
    ByMe,
    /// <summary>Only the other one blocked the user asking. Never tell them so directly.</summary>
    ByThem,
}

public sealed class BlockService(AppDbContext db, TimeProvider clock)
{
    public async Task<BlockState> GetStateAsync(string me, string other)
    {
        var blockers = await db.Blocks
            .Where(b => (b.BlockerId == me && b.BlockedId == other) || (b.BlockerId == other && b.BlockedId == me))
            .Select(b => b.BlockerId)
            .ToListAsync();
        return blockers.Contains(me) ? BlockState.ByMe : blockers.Count > 0 ? BlockState.ByThem : BlockState.None;
    }

    /// <summary>Everyone <paramref name="me"/> has blocked or is blocked by.</summary>
    public async Task<IReadOnlySet<string>> GetCutOffUserIdsAsync(string me) =>
        (await db.Blocks
            .Where(b => b.BlockerId == me || b.BlockedId == me)
            .Select(b => b.BlockerId == me ? b.BlockedId : b.BlockerId)
            .ToListAsync()).ToHashSet();

    /// <summary>Idempotent. Returns false if there is no such user.</summary>
    public async Task<bool> BlockAsync(string me, string other)
    {
        if (!await db.Users.AnyAsync(u => u.Id == other)) return false;

        var now = clock.GetUtcNow().UtcDateTime;
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Blocks" ("BlockerId", "BlockedId", "CreatedDate")
            VALUES ({me}, {other}, {now})
            ON CONFLICT DO NOTHING
            """);
        return true;
    }

    /// <summary>Returns false if there was nothing to undo.</summary>
    public async Task<bool> UnblockAsync(string me, string other) =>
        await db.Blocks.Where(b => b.BlockerId == me && b.BlockedId == other).ExecuteDeleteAsync() > 0;
}

using Application.Interfaces.Repositories;
using Domain.Entities;
using Domain.Enums;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Infrastructure.Repositories;

public class OutboxRepo(AppDbContext context) : IOutboxRepo
{
    public Task<(IReadOnlyList<OutboxMessage> Items, int TotalCount)> GetFailedPageAsync(int skip, int take) =>
        PageAsync(context.OutboxMessages.Where(m => m.Status == OutboxMessageStatus.Failed), m => m.LastAttemptAt, skip, take);

    // Failed at least once, or held back without a try of its own (OutboxMessage.IsHeldBack, the same terms); a held-back
    // one sorts by when it was saved
    public Task<(IReadOnlyList<OutboxMessage> Items, int TotalCount)> GetRetryingPageAsync(int skip, int take) =>
        PageAsync(context.OutboxMessages.Where(m => m.Status == OutboxMessageStatus.Pending
                && (m.Attempts > 0 || m.NextAttemptAt > (m.RetriedAt ?? m.CreatedAt))),
            m => m.LastAttemptAt ?? m.CreatedAt, skip, take);

    /// <summary>A page of these messages, latest first by <paramref name="when"/>, with what the lists show of each.</summary>
    private static async Task<(IReadOnlyList<OutboxMessage> Items, int TotalCount)> PageAsync(
        IQueryable<OutboxMessage> messages, System.Linq.Expressions.Expression<Func<OutboxMessage, DateTime?>> when, int skip, int take)
    {
        var totalCount = await messages.CountAsync();
        // The ID last (time-ordered), so messages tried at the same moment keep their place between pages
        var items = await messages.AsNoTracking()
            .Include(m => m.Lead)
            .Include(m => m.Installation).ThenInclude(i => i!.Customer)
            .Include(m => m.Installation).ThenInclude(i => i!.Address)
            .Include(m => m.RetriedBy)
            .OrderByDescending(when).ThenByDescending(m => m.Id)
            .Skip(skip).Take(take)
            .ToListAsync();
        return (items, totalCount);
    }

    public Task<bool> ExistsAsync(Guid id) => context.OutboxMessages.AnyAsync(m => m.Id == id);

    public void Add(OutboxMessage message) => context.OutboxMessages.Add(message);

    public Task<int> RetryFailedAsync(Guid? id, DateTime now, int retriedByUserId)
    {
        var failed = context.OutboxMessages.Where(m => m.Status == OutboxMessageStatus.Failed);
        if (id is { } one)
            failed = failed.Where(m => m.Id == one);
        var giveUpAt = now + OutboxMessage.DeliveryWindow;
        return failed.ExecuteUpdateAsync(s => s
            .SetProperty(m => m.Status, OutboxMessageStatus.Pending)
            .SetProperty(m => m.Attempts, 0)
            .SetProperty(m => m.NextAttemptAt, now)
            .SetProperty(m => m.GiveUpAt, giveUpAt)
            .SetProperty(m => m.RetriedAt, now)
            .SetProperty(m => m.RetriedByUserId, retriedByUserId));
    }
}

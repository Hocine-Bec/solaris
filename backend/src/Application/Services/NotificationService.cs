using Application.Common.Models;
using Application.DTOs.Common;
using Application.DTOs.Notifications;
using Application.Errors;
using Application.Interfaces.Repositories;
using Application.Interfaces.Services;
using Domain.Entities;

namespace Application.Services;

// A retry is one conditional update in PostgreSQL (only a row still Failed changes), so two Admins retrying the same
// email at once can't both succeed: one changes it, the other finds it no longer Failed.
public class NotificationService(IOutboxRepo outbox, IEmailService emails, TimeProvider time) : INotificationService
{
    public async Task<PagedResponse<FailedNotificationResponse>> GetFailedPageAsync(PageRequest request)
    {
        var (messages, totalCount) = await outbox.GetFailedPageAsync(request.Offset(), request.PageSize);
        var items = messages.Select(m =>
        {
            var (to, lead, installation) = About(m);
            return new FailedNotificationResponse(m.Id, m.Type.ToString(), to, lead, installation,
                m.CreatedAt, m.LastAttemptAt, m.Attempts, m.LastError, m.RetriedAt, m.RetriedBy?.Name);
        }).ToList();
        return new PagedResponse<FailedNotificationResponse>(items, request.Page, request.PageSize, totalCount);
    }

    public async Task<PagedResponse<RetryingNotificationResponse>> GetRetryingPageAsync(PageRequest request)
    {
        var (messages, totalCount) = await outbox.GetRetryingPageAsync(request.Offset(), request.PageSize);
        var items = messages.Select(m =>
        {
            var (to, lead, installation) = About(m);
            return new RetryingNotificationResponse(m.Id, m.Type.ToString(), to, lead, installation,
                m.CreatedAt, m.LastAttemptAt, m.NextAttemptAt, (int?)m.RetryDelay?.TotalSeconds, m.IsHeldBack, m.GiveUpAt,
                m.Attempts, m.LastError, m.RetriedAt, m.RetriedBy?.Name);
        }).ToList();
        return new PagedResponse<RetryingNotificationResponse>(items, request.Page, request.PageSize, totalCount);
    }

    /// <summary>To whom, and the lead or the installation it is about (exactly one).</summary>
    private (RecipientResponse To, LeadSummary? Lead, InstallationRef? Installation) About(OutboxMessage m)
    {
        var to = m.Lead is { } lead ? emails.RecipientOf(m.Type, lead) : emails.RecipientOf(m.Installation!);
        return (new RecipientResponse(to.Name, to.Address),
            m.Lead is { } l ? new LeadSummary(l.Id, l.FullName) : null,
            m.Installation is { } i ? new InstallationRef(i.Id, i.Address.Street) : null);
    }

    public async Task<Result> RetryAsync(Guid id, int actingUserId)
    {
        if (await outbox.RetryFailedAsync(id, Now(), actingUserId) == 1)
            return Result.Success();

        return await outbox.ExistsAsync(id)
            ? Result.Failure(NotificationErrors.NotFailed)
            : Result.Failure(NotificationErrors.NotFound(id));
    }

    public async Task<RetriedResponse> RetryAllAsync(int actingUserId) =>
        new(await outbox.RetryFailedAsync(null, Now(), actingUserId));

    private DateTime Now() => time.GetUtcNow().UtcDateTime;
}

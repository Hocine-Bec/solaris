using Application.Common.Models;
using Application.DTOs.Common;
using Application.DTOs.Notifications;

namespace Application.Interfaces.Services;

/// <summary>The emails still being tried and those that failed for good, and retrying the failed ones (FR-N2, BR-N2).</summary>
public interface INotificationService
{
    Task<PagedResponse<FailedNotificationResponse>> GetFailedPageAsync(PageRequest request);

    /// <summary>The emails the outbox is still trying after at least one failed attempt, newest attempt first.</summary>
    Task<PagedResponse<RetryingNotificationResponse>> GetRetryingPageAsync(PageRequest request);

    /// <summary>Sends a Failed email again, with another 24 hours; <paramref name="actingUserId"/> is recorded.</summary>
    Task<Result> RetryAsync(Guid id, int actingUserId);

    /// <summary>Sends every email Failed at this moment again, each with another 24 hours.</summary>
    Task<RetriedResponse> RetryAllAsync(int actingUserId);
}

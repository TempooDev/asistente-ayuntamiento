using AsistenteAyuntamiento.Application.Common.Interfaces;
using AsistenteAyuntamiento.Domain.Common.Enums;
using AsistenteAyuntamiento.Domain.Features.Arena;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AsistenteAyuntamiento.Infrastructure.Features.Chat;

/// <summary>
/// Deletes the chat conversations older than <c>Chat:RetentionDays</c> days (default 15), with their messages, and
/// the dead-letter copies of messages older than that, and removes the user id from the arena battles that were voted
/// on or have expired. Runs when the API starts and then every hour.
/// </summary>
/// <remarks>
/// A conversation is old when its last message (or, if it has none, its creation) is older than the period, so a
/// conversation that is still being used is never cut in the middle. The cleanup is operational and spans every
/// tenant, so it skips the tenant filters on purpose. It logs only counts, never content. A value of 0 or less
/// disables it.
/// </remarks>
public class ChatRetentionWorker(
    IConfiguration configuration,
    IServiceProvider serviceProvider,
    ILogger<ChatRetentionWorker> logger) : BackgroundService
{
    internal const int DefaultRetentionDays = 15;
    internal static readonly TimeSpan Interval = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var retentionDays = ReadRetentionDays();
        if (retentionDays <= 0)
        {
            logger.LogInformation("Chat retention is disabled (Chat:RetentionDays = {Days})", retentionDays);
            return;
        }

        using var timer = new PeriodicTimer(Interval);
        try
        {
            do
            {
                try
                {
                    await CleanAsync(retentionDays, DateTime.UtcNow, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // A failed run is retried at the next tick; the exception type is enough to diagnose it.
                    logger.LogError("Chat retention run failed: {ErrorType}", ex.GetType().Name);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Application is shutting down gracefully
        }
    }

    // An unparsable value must not stop the host at startup: fall back to the default and say so.
    private int ReadRetentionDays()
    {
        var raw = configuration["Chat:RetentionDays"];
        if (string.IsNullOrWhiteSpace(raw))
        {
            return DefaultRetentionDays;
        }

        if (int.TryParse(raw, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var days))
        {
            return days;
        }

        logger.LogWarning("Chat:RetentionDays is not a whole number; using the default of {Days} days", DefaultRetentionDays);
        return DefaultRetentionDays;
    }

    internal async Task<(int Sessions, int DeadLetters)> CleanAsync(
        int retentionDays, DateTime utcNow, CancellationToken cancellationToken)
    {
        if (retentionDays <= 0)
        {
            return (0, 0);
        }

        var cutoff = utcNow.AddDays(-retentionDays);

        using var scope = serviceProvider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();

        // Messages go with their session (cascade).
        var sessions = await db.ChatSessions
            .IgnoreQueryFilters()
            .Where(s => s.CreatedAt < cutoff && !s.Messages.Any(m => m.CreatedAt >= cutoff))
            .ExecuteDeleteAsync(cancellationToken);

        var deadLetters = await db.FailedChatMessages
            .Where(m => m.FailedAt < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

        if (sessions > 0 || deadLetters > 0)
        {
            logger.LogInformation(
                "Chat retention ({Days} days): deleted {Sessions} conversations and {DeadLetters} dead letters",
                retentionDays, sessions, deadLetters);
        }

        // Arena battles stay for the analytics and the pipeline selector, but without the user who started them:
        // a vote anonymises its battle, and a battle never voted is anonymised when it expires (it can no longer
        // be voted on, as its conversation is gone).
        var anonymised = await db.ArenaBattles
            .IgnoreQueryFilters()
            .Where(b => b.UserId != ArenaBattle.AnonymousUserId
                && (b.Winner != BattleWinner.Pending || b.CreatedAt < cutoff))
            .ExecuteUpdateAsync(s => s.SetProperty(b => b.UserId, ArenaBattle.AnonymousUserId), cancellationToken);
        if (anonymised > 0)
        {
            logger.LogInformation("Chat retention ({Days} days): anonymised {Battles} arena battles", retentionDays, anonymised);
        }

        return (sessions, deadLetters);
    }
}

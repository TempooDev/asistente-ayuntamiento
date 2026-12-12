using AsistenteAyuntamiento.Application.Common.Interfaces;
using AsistenteAyuntamiento.Domain.Features.Chat.Entities;
using AsistenteAyuntamiento.Infrastructure.Data;
using AsistenteAyuntamiento.Infrastructure.Features.Chat;
using AsistenteAyuntamiento.Infrastructure.Tests.Features.Messaging;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Testcontainers.PostgreSql;

namespace AsistenteAyuntamiento.Infrastructure.Tests.Features.Chat;

/// <summary>Chat retention against a real PostgreSQL: old conversations go, recent ones stay, for every tenant.</summary>
public sealed class ChatRetentionWorkerTests : IAsyncLifetime
{
    private static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
    private PostgreSqlContainer? _postgres;

    public async Task InitializeAsync()
    {
        if (!DockerFactAttribute.IsDockerAvailable) return;
        _postgres = new PostgreSqlBuilder("pgvector/pgvector:pg17").Build();
        await _postgres.StartAsync();
        await using var db = NewContext("org_a");
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        if (_postgres is not null) await _postgres.DisposeAsync();
    }

    private AppDbContext NewContext(string tenant) => new(
        new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(_postgres!.GetConnectionString(), o => o.UseVector()).Options,
        Mock.Of<ICurrentTenantService>(t => t.TenantId == tenant));

    private ChatRetentionWorker CreateWorker()
    {
        var services = new ServiceCollection();
        services.AddScoped<IAppDbContext>(_ => NewContext("worker-has-no-tenant"));
        return new ChatRetentionWorker(
            new ConfigurationBuilder().Build(), services.BuildServiceProvider(), NullLogger<ChatRetentionWorker>.Instance);
    }

    private async Task<Guid> AddSessionAsync(string tenant, int createdDaysAgo, params int[] messageDaysAgo)
    {
        var session = new ChatSession
        {
            Id = Guid.NewGuid(), UserId = "auth0|u", TenantId = tenant, CreatedAt = Now.AddDays(-createdDaysAgo),
        };
        foreach (var days in messageDaysAgo)
        {
            session.Messages.Add(new ChatMessage
            {
                Id = Guid.NewGuid(), Role = "user", Content = "consulta", CreatedAt = Now.AddDays(-days),
            });
        }
        await using var db = NewContext(tenant);
        db.ChatSessions.Add(session);
        await db.SaveChangesAsync();
        return session.Id;
    }

    private async Task<List<Guid>> SessionIdsAsync()
    {
        await using var db = NewContext("org_a");
        return await db.ChatSessions.IgnoreQueryFilters().Select(s => s.Id).ToListAsync();
    }

    [DockerFact]
    public async Task Deletes_old_conversations_of_every_tenant_with_their_messages_and_keeps_the_recent_ones()
    {
        var oldA = await AddSessionAsync("org_a", 30, 30, 16);
        var oldB = await AddSessionAsync("org_b", 40, 40);
        var recent = await AddSessionAsync("org_a", 3, 3);
        var emptyRecent = await AddSessionAsync("org_b", 1);
        var emptyOld = await AddSessionAsync("org_b", 20);

        var (sessions, _) = await CreateWorker().CleanAsync(15, Now, CancellationToken.None);

        sessions.Should().Be(3);
        (await SessionIdsAsync()).Should().BeEquivalentTo([recent, emptyRecent]);
        await using var db = NewContext("org_a");
        (await db.ChatMessages.IgnoreQueryFilters().CountAsync(m => m.SessionId == oldA || m.SessionId == oldB))
            .Should().Be(0, "messages are deleted with their session");
        (await db.ChatMessages.IgnoreQueryFilters().CountAsync(m => m.SessionId == recent)).Should().Be(1);
        (await SessionIdsAsync()).Should().NotContain(emptyOld);
    }

    [DockerFact]
    public async Task A_recent_message_keeps_an_old_conversation_whole()
    {
        var active = await AddSessionAsync("org_a", 20, 20, 10, 2);

        await CreateWorker().CleanAsync(15, Now, CancellationToken.None);

        (await SessionIdsAsync()).Should().Contain(active);
        await using var db = NewContext("org_a");
        (await db.ChatMessages.IgnoreQueryFilters().CountAsync(m => m.SessionId == active)).Should().Be(3);
    }

    [DockerFact]
    public async Task Deletes_old_dead_letters_only()
    {
        await using (var db = NewContext("org_a"))
        {
            db.FailedChatMessages.AddRange(
                new FailedChatMessage { Id = Guid.NewGuid(), SessionId = Guid.NewGuid(), Role = "user", Content = "a", FailedAt = Now.AddDays(-20) },
                new FailedChatMessage { Id = Guid.NewGuid(), SessionId = Guid.NewGuid(), Role = "user", Content = "b", FailedAt = Now.AddDays(-2) });
            await db.SaveChangesAsync();
        }

        var (_, deadLetters) = await CreateWorker().CleanAsync(15, Now, CancellationToken.None);

        deadLetters.Should().Be(1);
        await using var check = NewContext("org_a");
        (await check.FailedChatMessages.Select(m => m.Content).ToListAsync()).Should().Equal("b");
    }

    [DockerFact]
    public async Task Does_nothing_when_retention_is_disabled()
    {
        var old = await AddSessionAsync("org_a", 90, 90);

        var result = await CreateWorker().CleanAsync(0, Now, CancellationToken.None);

        result.Should().Be((0, 0));
        (await SessionIdsAsync()).Should().Contain(old);
    }
}

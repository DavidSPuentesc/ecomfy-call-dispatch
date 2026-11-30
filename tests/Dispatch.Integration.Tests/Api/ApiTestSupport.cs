using System.Collections.Concurrent;
using System.Text.Json;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Infrastructure.Realtime;
using Dispatch.Tests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Dispatch.Integration.Tests.Api;

/// <summary>
/// The real API over fake ports: stubbed use cases (until WP3 merges) and in-memory read repositories (until WP2).
/// Background loops are removed so nothing runs on wall-clock time during a test.
/// </summary>
public sealed class ApiFactory : WebApplicationFactory<Program>
{
    public FakeClock Clock { get; } = new();
    public UseCaseStubs UseCases { get; } = new();
    public FakeCallRepository Calls { get; } = new();
    public FakeAgentRepository Agents { get; } = new();

    public SseHub Hub => Services.GetRequiredService<SseHub>();

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton<IClock>(Clock);
            services.AddSingleton<ICallRepository>(Calls);
            services.AddSingleton<IAgentRepository>(Agents);
            services.AddSingleton(UseCases);
            services.AddSingleton(typeof(IUseCase<,>), typeof(StubUseCase<,>));

            // Closed IUseCase registrations (WP3) would win over the open stub, and our hosted loops use real time.
            var ours = services.Where(d =>
                (d.ServiceType.IsGenericType && d.ServiceType.GetGenericTypeDefinition() == typeof(IUseCase<,>) && !d.ServiceType.IsGenericTypeDefinition)
                || (d.ServiceType == typeof(IHostedService) && d.ImplementationType?.Namespace?.StartsWith("Dispatch", StringComparison.Ordinal) == true)).ToList();
            foreach (var descriptor in ours) services.Remove(descriptor);
        });
}

/// <summary>Per-command handlers for StubUseCase, plus every command the API sent.</summary>
public sealed class UseCaseStubs
{
    private readonly ConcurrentDictionary<Type, Delegate> _handlers = new();

    public ConcurrentQueue<object> Received { get; } = new();

    public void On<TCommand, TResult>(Func<TCommand, Result<TResult>> handler) => _handlers[typeof(TCommand)] = handler;

    public Result<TResult> Handle<TCommand, TResult>(TCommand command)
    {
        Received.Enqueue(command!);
        if (!_handlers.TryGetValue(typeof(TCommand), out var handler))
            throw new InvalidOperationException($"No stub for {typeof(TCommand).Name}.");
        return ((Func<TCommand, Result<TResult>>)handler)(command);
    }

    public T Single<T>() => Received.OfType<T>().Single();
}

public sealed class StubUseCase<TCommand, TResult>(UseCaseStubs stubs) : IUseCase<TCommand, TResult>
{
    public Task<Result<TResult>> ExecuteAsync(TCommand command, CancellationToken ct) =>
        Task.FromResult(stubs.Handle<TCommand, TResult>(command));
}

/// <summary>Reads are data you set; writes are not used by the API (they go through use cases) except AppendEvents.</summary>
public sealed class FakeCallRepository : ICallRepository
{
    public List<CallDto> CallList { get; } = [];
    public Dictionary<Guid, List<CallEventDto>> Events { get; } = [];
    public MetricsDto Metrics { get; set; } = new(0, 0, 0, 0, 0, 0, 0, 0, 0, null, null, null, null, null, 0, null, 0, 0);
    public CallQuery? LastQuery { get; private set; }
    public ConcurrentQueue<DomainEvent> Appended { get; } = new();

    public Task<CallDto?> GetCallAsync(Guid callId, CancellationToken ct) => Task.FromResult(CallList.FirstOrDefault(c => c.Id == callId));

    public Task<IReadOnlyList<CallDto>> ListCallsAsync(CallQuery query, CancellationToken ct)
    {
        LastQuery = query;
        return Task.FromResult<IReadOnlyList<CallDto>>(CallList);
    }

    public Task<IReadOnlyList<CallEventDto>> GetEventsAsync(Guid callId, CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<CallEventDto>>(Events.TryGetValue(callId, out var e) ? e : []);

    public Task<MetricsDto> GetMetricsAsync(CancellationToken ct) => Task.FromResult(Metrics);

    public Task AppendEventsAsync(IReadOnlyList<DomainEvent> events, CancellationToken ct)
    {
        foreach (var e in events) Appended.Enqueue(e);
        return Task.CompletedTask;
    }

    public Task<Result<ReceiveCallResult>> ReceiveCallAsync(ReceiveCallCommand command, DateTimeOffset receivedAt, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<AcceptOfferResult>> AcceptOfferAsync(AcceptOfferCommand command, DateTimeOffset requestedAt, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<RejectOfferResult>> RejectOfferAsync(RejectOfferCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<Unit>> AckOfferAsync(AckOfferCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<CallEndedResult>> HangupAsync(HangupCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<CallEndedResult>> CompleteAsync(CompleteCallCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<CallEndedResult>> CompleteByProviderAsync(ProviderCompletedCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<ExpiredCall>> ExpireRingingAsync(CancellationToken ct) => throw new NotSupportedException();
}

public sealed class FakeAgentRepository : IAgentRepository
{
    public List<CampaignDto> CampaignList { get; } = [];
    public List<AgentDto> AgentList { get; } = [];

    public Task<IReadOnlyList<CampaignDto>> ListCampaignsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<CampaignDto>>(CampaignList);
    public Task<IReadOnlyList<AgentDto>> ListAgentsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<AgentDto>>(AgentList);

    public Task<AgentSnapshotDto?> GetSnapshotAsync(string agentId, CancellationToken ct) =>
        Task.FromResult(AgentList.FirstOrDefault(a => a.Id == agentId) is { } agent ? new AgentSnapshotDto(agent, []) : null);

    public Task<Result<CampaignDto>> CreateCampaignAsync(CreateCampaignCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<AgentDto>> RegisterAgentAsync(RegisterAgentCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<AgentStatusChanged>> SetStatusAsync(SetAgentStatusCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<Result<Unit>> HeartbeatAsync(HeartbeatCommand command, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<AgentStatusChanged>> MarkStaleAgentsOfflineAsync(CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<ReapedCall>> ReapStaleAssignedAsync(CancellationToken ct) => throw new NotSupportedException();
}

public static class TestData
{
    public static AgentDto Agent(string id) =>
        new(id, $"Agent {id}", AgentStatus.AVAILABLE, ["HEALTH_INSURANCE"], ["MEDICARE"], null, null, 0, 0);

    public static CallDto Call(Guid id) =>
        new(id, "SIM-1", "+13055550123", "HEALTH_INSURANCE", "MEDICARE", CallStatus.RINGING, null,
            new DateTimeOffset(2026, 11, 28, 22, 0, 0, TimeSpan.Zero), null, null, null, null, null, null, 180);

    public static async Task<JsonElement> JsonAsync(this HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    /// <summary>
    /// Waits for server work the test cannot await (delivery marks are written after the frame is flushed).
    /// No sleep: it yields and re-checks; the token only makes a hang fail fast.
    /// </summary>
    public static async Task UntilAsync(Func<Task<bool>> condition, CancellationToken ct)
    {
        while (!await condition())
        {
            ct.ThrowIfCancellationRequested();
            await Task.Yield();
        }
    }

    public static async Task<string> ErrorCodeAsync(this HttpResponseMessage response) =>
        (await response.JsonAsync()).GetProperty("error").GetProperty("code").GetString()!;
}

/// <summary>Minimal SSE reader for tests: returns the next (event, data) frame, skipping ": ping" comments.</summary>
public sealed class SseReader(Stream stream)
{
    private readonly StreamReader _reader = new(stream);

    public async Task<(string Event, JsonElement Data)> NextAsync(CancellationToken ct)
    {
        string? type = null, data = null;
        while (true)
        {
            var line = await _reader.ReadLineAsync(ct) ?? throw new EndOfStreamException("SSE stream closed.");
            if (line.Length == 0)
            {
                if (type is not null) return (type, JsonDocument.Parse(data!).RootElement);
                continue;
            }
            if (line.StartsWith("event: ", StringComparison.Ordinal)) type = line["event: ".Length..];
            else if (line.StartsWith("data: ", StringComparison.Ordinal)) data = line["data: ".Length..];
        }
    }
}

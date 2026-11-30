using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Tests.Support;

namespace Dispatch.Application.Tests;

public sealed class LifecycleTests
{
    private readonly FakeClock _clock = new();
    private readonly RecordingEventPublisher _events = new();
    private static ReceiveCallCommand Incoming(string id = "provider-call") => new("simulated", id, "+13055550123", "health", "medicare", null, 180);

    private InMemoryRepositories Store(params string[] agents)
    {
        var store = new InMemoryRepositories(_clock);
        foreach (var id in agents)
            store.Agents[id] = new(id, id, AgentStatus.AVAILABLE, ["health"], ["medicare"], null, _clock.UtcNow, 0, 0);
        return store;
    }

    [Fact]
    public async Task ring_timeout_marks_unanswered_after_30s_fake_clock()
    {
        var store = Store("one", "two");
        var call = (await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming())).Value!;
        var expiry = new ExpireRinging(store, _events, _clock);
        _clock.Advance(TimeSpan.FromSeconds(29));
        Assert.Empty((await expiry.ExecuteAsync(new())).Value!);
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Single((await expiry.ExecuteAsync(new())).Value!);
        Assert.Equal(CallStatus.UNANSWERED, store.Calls[call.CallId].Status);
        Assert.All(store.Offers, o => Assert.Equal(OfferStatus.EXPIRED, o.Status));
        Assert.Contains(_events.Events, e => e.Type == EventTypes.CallUnanswered && e.At == _clock.UtcNow);
        Assert.Empty((await expiry.ExecuteAsync(new())).Value!);
    }

    [Fact]
    public async Task caller_hangup_while_ringing_cancels_all_offers()
    {
        var store = Store("one", "two");
        var call = (await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming())).Value!;
        var hangup = new HangupCall(store, _events, _clock);
        Assert.True((await hangup.ExecuteAsync(new("simulated", "provider-call", null))).IsSuccess);
        Assert.Equal(CallStatus.ABANDONED, store.Calls[call.CallId].Status);
        Assert.All(store.Offers, o => Assert.Equal(OfferStatus.CANCELLED, o.Status));
        var count = _events.Events.Count;
        await hangup.ExecuteAsync(new("simulated", "provider-call", null));
        Assert.Equal(count, _events.Events.Count);
    }

    [Fact]
    public async Task no_eligible_agents_ends_as_NO_AGENT_AVAILABLE_with_event()
    {
        var store = Store();
        var result = await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming());
        Assert.Equal(CallStatus.NO_AGENT_AVAILABLE, result.Value!.Status);
        Assert.Empty(store.Offers);
        Assert.Contains(_events.Events, e => e.Type == EventTypes.CallNoAgent && e.CallId == result.Value.CallId);
    }

    [Fact]
    public async Task duplicate_event_returns_existing_call_without_publishing_offers()
    {
        var store = Store("one");
        var receive = new ReceiveCall(store, _events, _clock);
        var first = (await receive.ExecuteAsync(Incoming())).Value!;
        var count = _events.Events.Count;
        var duplicate = (await receive.ExecuteAsync(Incoming())).Value!;
        Assert.True(duplicate.Duplicate);
        Assert.Equal(first.CallId, duplicate.CallId);
        Assert.Equal(count, _events.Events.Count);
        Assert.Single(store.Offers);
    }

    [Fact]
    public async Task events_are_published_only_after_successful_commit()
    {
        var store = Store("one");
        store.BeforeCommit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        store.ContinueCommit = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var pending = new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming());
        await store.BeforeCommit.Task;
        Assert.False(store.Committed);
        Assert.Empty(_events.Events);
        store.ContinueCommit.SetResult();
        Assert.True((await pending).IsSuccess);
        Assert.True(store.Committed);
        Assert.NotEmpty(_events.Events);
    }

    [Fact]
    public async Task failed_transaction_publishes_nothing_and_preserves_error()
    {
        var store = Store("one");
        store.Failure = new(ErrorCodes.RetryExhausted, "Transaction aborted three times.");
        var result = await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming());
        Assert.Equal(store.Failure, result.Error);
        Assert.Empty(_events.Events);
        Assert.Empty(store.Calls);
    }

    [Fact]
    public async Task ring_all_selects_only_eligible_by_campaign_product_and_status()
    {
        var store = Store("eligible", "busy", "offline", "campaign", "product", "stale");
        store.Agents["busy"] = store.Agents["busy"] with { Status = AgentStatus.BUSY };
        store.Agents["offline"] = store.Agents["offline"] with { Status = AgentStatus.OFFLINE };
        store.Agents["campaign"] = store.Agents["campaign"] with { Campaigns = ["other"] };
        store.Agents["product"] = store.Agents["product"] with { Products = ["other"] };
        store.Agents["stale"] = store.Agents["stale"] with { LastSeenAt = _clock.UtcNow.AddSeconds(-15) };
        var result = await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming());
        Assert.Equal("eligible", Assert.Single(result.Value!.OfferedAgentIds));
    }

    [Fact]
    public async Task agent_returns_available_when_call_completes()
    {
        var store = Store("one", "two");
        var call = (await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming())).Value!;
        Assert.True((await new AcceptOffer(store, _events, _clock).ExecuteAsync(new(call.CallId, "one"))).IsSuccess);
        Assert.Equal(AgentStatus.BUSY, store.Agents["one"].Status);
        Assert.Contains(_events.Events, e => e.Type == EventTypes.CallTaken && e.AgentId == "two");
        var complete = new CompleteCall(store, _events, _clock);
        Assert.True((await complete.ExecuteAsync(new CompleteCallCommand(call.CallId, "one"))).IsSuccess);
        Assert.Equal(AgentStatus.AVAILABLE, store.Agents["one"].Status);
        Assert.Null(store.Agents["one"].CurrentCallId);
        var count = _events.Events.Count;
        await complete.ExecuteAsync(new CompleteCallCommand(call.CallId, "one"));
        Assert.Equal(count, _events.Events.Count);
    }

    [Fact]
    public async Task stale_agents_expire_offers_and_assigned_calls_fail_after_grace()
    {
        var store = Store("one", "two");
        var call = (await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming())).Value!;
        await new AcceptOffer(store, _events, _clock).ExecuteAsync(new(call.CallId, "one"));
        var reaper = new ReapStaleAgents(store, _events, _clock);
        _clock.Advance(TimeSpan.FromSeconds(15));
        var stale = (await reaper.ExecuteAsync(new())).Value!;
        Assert.Single(stale.WentOffline);
        Assert.Empty(stale.Reaped);
        Assert.Equal(CallStatus.ASSIGNED, store.Calls[call.CallId].Status);
        _clock.Advance(TimeSpan.FromSeconds(45));
        Assert.Single((await reaper.ExecuteAsync(new())).Value!.Reaped);
        Assert.Equal(CallStatus.FAILED, store.Calls[call.CallId].Status);
        Assert.Equal(AgentStatus.OFFLINE, store.Agents["one"].Status);
        Assert.Null(store.Agents["one"].CurrentCallId);
    }

    [Fact]
    public async Task heartbeat_does_not_restore_offline_status()
    {
        var store = Store("one");
        var status = new SetAgentStatus(store, _events, _clock);
        await status.ExecuteAsync(new("one", AgentStatus.OFFLINE));
        await new RecordHeartbeat(store).ExecuteAsync(new("one"));
        Assert.Equal(AgentStatus.OFFLINE, store.Agents["one"].Status);
        await status.ExecuteAsync(new("one", AgentStatus.AVAILABLE));
        Assert.Equal(_clock.UtcNow, store.Agents["one"].LastSeenAt);
    }

    [Fact]
    public async Task sweeper_tick_always_sweeps_and_is_idempotent()
    {
        var store = Store("one");
        var sweeper = new SweeperService(new(store, _events, _clock), new(store, _events, _clock));
        await sweeper.TickAsync();
        var call = (await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming())).Value!;
        // Back-dated ring start: the next tick, with no time elapsed, must still sweep (the host owns the interval).
        store.Calls[call.CallId] = store.Calls[call.CallId] with { RingingAt = _clock.UtcNow.AddSeconds(-30) };
        await sweeper.TickAsync();
        Assert.Equal(CallStatus.UNANSWERED, store.Calls[call.CallId].Status);
        var count = _events.Events.Count;
        await sweeper.TickAsync();
        Assert.Equal(count, _events.Events.Count);
    }

    [Fact]
    public async Task accept_fans_out_assigned_taken_and_cancels_winner_other_offers()
    {
        var store = Store("one", "two");
        var receive = new ReceiveCall(store, _events, _clock);
        var first = (await receive.ExecuteAsync(Incoming("first"))).Value!;
        var second = (await receive.ExecuteAsync(Incoming("second"))).Value!;
        _events.Events.Clear();

        var accepted = (await new AcceptOffer(store, _events, _clock).ExecuteAsync(new(first.CallId, "one"))).Value!;

        // AgentId + CallId set: the publisher routes it to the winner's stream and the dashboard.
        var assigned = Assert.Single(_events.Events, e => e.Type == EventTypes.CallAssigned);
        Assert.Equal((first.CallId, "one", accepted.AssignedAt), (assigned.CallId!.Value, assigned.AgentId!, assigned.At));
        var taken = Assert.Single(_events.Events, e => e.Type == EventTypes.CallTaken);
        Assert.Equal((first.CallId, "two"), (taken.CallId!.Value, taken.AgentId!));
        Assert.Contains(_events.Events, e => e.Type == EventTypes.OfferCancelled && e.CallId == first.CallId && e.AgentId == "two");
        Assert.Contains(_events.Events, e => e.Type == EventTypes.OfferCancelled && e.CallId == second.CallId && e.AgentId == "one");
        Assert.DoesNotContain(_events.Events, e => e.Type == EventTypes.OfferCancelled && e.CallId == second.CallId && e.AgentId == "two");
        Assert.Contains(_events.Events, e => e.Type == EventTypes.AgentStatusChanged && e.AgentId == "one");
    }

    [Fact]
    public async Task offers_are_published_even_if_the_post_commit_read_fails()
    {
        var store = Store("one", "two");
        store.FailReads = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming()));
        Assert.Equal(["one", "two"], _events.Events.Where(e => e.Type == EventTypes.OfferCreated).Select(e => e.AgentId!).Order());
    }

    [Fact]
    public async Task no_agent_event_uses_the_committed_end_time()
    {
        var store = Store();
        store.AfterCommit = () => _clock.Advance(TimeSpan.FromSeconds(1));
        var result = (await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming())).Value!;
        var noAgent = Assert.Single(_events.Events, e => e.Type == EventTypes.CallNoAgent);
        Assert.Equal(store.Calls[result.CallId].EndedAt, noAgent.At);
        Assert.NotEqual(_clock.UtcNow, noAgent.At);
    }

    [Fact]
    public async Task registration_rejection_ack_and_provider_completion_follow_ports()
    {
        var store = Store();
        var campaign = await new CreateCampaign(store).ExecuteAsync(new("health", "Health"));
        Assert.Equal("health", campaign.Value!.Id);
        var registered = await new RegisterAgent(store, _events, _clock).ExecuteAsync(new(null, "Agent", ["health"], ["medicare"], null));
        var id = registered.Value!.Id;
        Assert.False(string.IsNullOrWhiteSpace(id));
        await new SetAgentStatus(store, _events, _clock).ExecuteAsync(new(id, AgentStatus.AVAILABLE));
        var receive = new ReceiveCall(store, _events, _clock);
        var first = (await receive.ExecuteAsync(Incoming("first"))).Value!;
        Assert.True((await new AckOffer(store).ExecuteAsync(new(first.CallId, id))).IsSuccess);
        Assert.True((await new RejectOffer(store, _events, _clock).ExecuteAsync(new(first.CallId, id))).IsSuccess);
        Assert.Equal(OfferStatus.REJECTED, Assert.Single(store.Offers).Status);
        var second = (await receive.ExecuteAsync(Incoming("second"))).Value!;
        await new AcceptOffer(store, _events, _clock).ExecuteAsync(new(second.CallId, id));
        var completed = await new CompleteCall(store, _events, _clock).ExecuteAsync(new ProviderCompletedCommand("simulated", "second", null));
        Assert.Equal(CallStatus.COMPLETED, completed.Value!.Status);
    }

    [Fact]
    public async Task failed_accept_emits_no_events()
    {
        var store = Store("one");
        var call = (await new ReceiveCall(store, _events, _clock).ExecuteAsync(Incoming())).Value!;
        _clock.Advance(TimeSpan.FromSeconds(30));
        var count = _events.Events.Count;
        var result = await new AcceptOffer(store, _events, _clock).ExecuteAsync(new(call.CallId, "one"));
        Assert.Equal(ErrorCodes.AgentNotAvailable, result.Error?.Code);
        Assert.Equal(count, _events.Events.Count);
    }
}

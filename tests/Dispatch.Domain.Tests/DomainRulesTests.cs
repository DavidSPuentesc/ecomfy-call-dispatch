using Dispatch.Domain;

namespace Dispatch.Domain.Tests;

public sealed class DomainRulesTests
{
    private static readonly (CallStatus From, CallStatus To)[] ValidCalls =
    [
        (CallStatus.RECEIVED, CallStatus.RINGING),
        (CallStatus.RECEIVED, CallStatus.NO_AGENT_AVAILABLE),
        (CallStatus.RINGING, CallStatus.ASSIGNED),
        (CallStatus.RINGING, CallStatus.UNANSWERED),
        (CallStatus.RINGING, CallStatus.ABANDONED),
        (CallStatus.ASSIGNED, CallStatus.COMPLETED),
        (CallStatus.ASSIGNED, CallStatus.FAILED)
    ];

    [Fact]
    public void call_state_machine_allows_every_documented_transition()
    {
        foreach (var (from, to) in ValidCalls)
            Assert.Equal(Transition.Allowed, CallStateMachine.CanTransition(from, to));
    }

    [Fact]
    public void call_state_machine_rejects_invalid_transitions()
    {
        foreach (var from in Enum.GetValues<CallStatus>())
        foreach (var to in Enum.GetValues<CallStatus>())
        {
            if (ValidCalls.Contains((from, to))) continue;
            Assert.Equal(Transition.Rejected("INVALID_TRANSITION"), CallStateMachine.CanTransition(from, to));
        }
    }

    [Theory]
    [InlineData(CallStatus.RECEIVED, false)]
    [InlineData(CallStatus.RINGING, false)]
    [InlineData(CallStatus.ASSIGNED, false)]
    [InlineData(CallStatus.COMPLETED, true)]
    [InlineData(CallStatus.UNANSWERED, true)]
    [InlineData(CallStatus.NO_AGENT_AVAILABLE, true)]
    [InlineData(CallStatus.ABANDONED, true)]
    [InlineData(CallStatus.FAILED, true)]
    public void terminal_states_cannot_reopen(CallStatus status, bool terminal)
        => Assert.Equal(terminal, CallStateMachine.IsTerminal(status));

    [Fact]
    public void offers_can_only_leave_pending_once()
    {
        foreach (var from in Enum.GetValues<OfferStatus>())
        foreach (var to in Enum.GetValues<OfferStatus>())
        {
            var expected = from == OfferStatus.PENDING && to != OfferStatus.PENDING;
            var result = OfferStateMachine.CanTransition(from, to);
            Assert.Equal(expected, result.IsAllowed);
            Assert.Equal(expected ? null : "INVALID_TRANSITION", result.Reason);
        }
    }

    [Fact]
    public void manual_agent_status_changes_preserve_active_assignment()
    {
        foreach (var from in Enum.GetValues<AgentStatus>())
        foreach (var to in Enum.GetValues<AgentStatus>())
        foreach (var holdsCall in new[] { false, true })
        {
            var expected = !holdsCall || (from == AgentStatus.BUSY && to == AgentStatus.BUSY);
            var result = AgentStateMachine.CanTransition(from, to, holdsCall);
            Assert.Equal(expected, result.IsAllowed);
            Assert.Equal(expected ? null : "INVALID_TRANSITION", result.Reason);
        }
    }

    [Fact]
    public void agent_returns_available_when_call_completes()
    {
        Assert.True(CallStateMachine.CanTransition(CallStatus.ASSIGNED, CallStatus.COMPLETED).IsAllowed);
        Assert.True(AgentStateMachine.CanTransition(AgentStatus.BUSY, AgentStatus.AVAILABLE, holdsCall: false).IsAllowed);
        Assert.False(AgentStateMachine.CanTransition(AgentStatus.BUSY, AgentStatus.AVAILABLE, holdsCall: true).IsAllowed);
    }

    [Fact]
    public void ring_all_selects_only_eligible_by_campaign_product_and_status()
    {
        var call = NewCall();
        AgentInfo[] agents =
        [
            new("eligible", AgentStatus.AVAILABLE, ["other", "campaign"], ["other", "product"], null),
            new("campaign", AgentStatus.AVAILABLE, ["other"], ["product"], null),
            new("product", AgentStatus.AVAILABLE, ["campaign"], ["other"], null),
            new("busy", AgentStatus.BUSY, ["campaign"], ["product"], null),
            new("offline", AgentStatus.OFFLINE, ["campaign"], ["product"], null),
            new("assigned", AgentStatus.AVAILABLE, ["campaign"], ["product"], call.Id),
            new("empty", AgentStatus.AVAILABLE, [], [], null),
            new("case", AgentStatus.AVAILABLE, ["CAMPAIGN"], ["PRODUCT"], null)
        ];
        Assert.Equal(["eligible"], agents.Where(agent => Eligibility.IsEligible(agent, call)).Select(agent => agent.Id));
    }

    [Fact]
    public void ring_deadline_uses_the_supplied_instant_and_timeout()
    {
        var start = new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
        Assert.Equal(start.AddSeconds(30), Lifecycle.RingDeadline(start, TimeSpan.FromSeconds(30)));
        Assert.Equal(start, Lifecycle.RingDeadline(start, TimeSpan.Zero));
    }

    [Fact]
    public void expiry_wins_exactly_at_deadline_only_while_ringing()
    {
        var deadline = new DateTimeOffset(2026, 11, 29, 10, 0, 30, TimeSpan.Zero);
        var call = NewCall() with { RingExpiresAt = deadline };
        Assert.False(Lifecycle.IsExpired(call, deadline.AddTicks(-1)));
        Assert.True(Lifecycle.IsExpired(call, deadline));
        Assert.True(Lifecycle.IsExpired(call, deadline.AddTicks(1)));
        Assert.False(Lifecycle.IsExpired(call with { RingExpiresAt = null }, deadline));
        foreach (var status in Enum.GetValues<CallStatus>().Where(status => status != CallStatus.RINGING))
            Assert.False(Lifecycle.IsExpired(call with { Status = status }, deadline));
    }

    private static CallInfo NewCall() => new(Guid.Parse("00000000-0000-0000-0000-000000000001"), "campaign", "product", CallStatus.RINGING, null);
}

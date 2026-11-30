using System.Text.Json;
using Dispatch.Simulator;

namespace Dispatch.Simulator.Tests;

public class SimulatorTests
{
    private static readonly string[] Profiles = ["fast", "slow", "selective", "unstable", "manual"];

    [Fact]
    public void simulator_same_seed_same_decisions()
    {
        var first = new Decisions(42);
        var second = new Decisions(42);
        foreach (var profile in Profiles)
            for (var i = 0; i < 100; i++)
                Assert.Equal(first.Next(profile, .2, 150), second.Next(profile, .2, 150));
    }

    [Fact]
    public void different_seed_changes_decisions()
    {
        var first = new Decisions(1);
        var second = new Decisions(2);
        Assert.Contains(Enumerable.Range(0, 20), _ => first.Next("fast", 0, 0) != second.Next("fast", 0, 0));
    }

    [Theory]
    [InlineData("fast", 100, 500)]
    [InlineData("selective", 100, 500)]
    [InlineData("slow", 5000, 10000)]
    public void profile_delays_stay_in_bounds(string profile, int min, int max)
    {
        var decisions = new Decisions(7);
        for (var i = 0; i < 500; i++)
        {
            var d = decisions.Next(profile, 0, 0);
            Assert.InRange(d.DelayMs, min, max);
            Assert.Contains(d.Action, profile == "selective" ? new[] { "accept", "reject" } : new[] { "accept" });
        }
    }

    [Fact]
    public void jitter_adds_at_most_jitter_ms()
    {
        var decisions = new Decisions(7);
        for (var i = 0; i < 500; i++) Assert.InRange(decisions.Next("fast", 0, 150).DelayMs, 100, 650);
    }

    [Fact]
    public void manual_profile_always_skips()
    {
        var decisions = new Decisions(3);
        for (var i = 0; i < 50; i++) Assert.Equal(new Decision("skip", 0), decisions.Next("manual", 1, 100));
    }

    [Fact]
    public void disconnect_rate_one_always_disconnects()
    {
        var decisions = new Decisions(3);
        for (var i = 0; i < 50; i++) Assert.Equal("disconnect", decisions.Next("fast", 1, 0).Action);
    }

    [Fact]
    public void decision_seed_is_stable_across_processes()
    {
        // Pinned value: string.GetHashCode is randomized per process, this hash must not be.
        Assert.Equal(Bot.DecisionSeed(42, "AGT-001", "c1"), Bot.DecisionSeed(42, "AGT-001", "c1"));
        Assert.Equal(1993760628, Bot.DecisionSeed(42, "AGT-001", "c1"));
        Assert.NotEqual(Bot.DecisionSeed(42, "AGT-001", "c1"), Bot.DecisionSeed(42, "AGT-002", "c1"));
        Assert.NotEqual(Bot.DecisionSeed(42, "AGT-001", "c1"), Bot.DecisionSeed(43, "AGT-001", "c1"));
    }

    [Fact]
    public void segments_use_server_events_and_the_winner_accept()
    {
        var events = JsonSerializer.Deserialize<JsonElement>("""
            [
              { "type": "call.received",   "agentId": null,      "at": "2026-11-28T22:00:00.000Z", "payload": {} },
              { "type": "offers.created",  "agentId": null,      "at": "2026-11-28T22:00:00.012Z", "payload": {} },
              { "type": "accept.received", "agentId": "AGT-002", "at": "2026-11-28T22:00:00.300Z", "payload": {} },
              { "type": "accept.received", "agentId": "AGT-001", "at": "2026-11-28T22:00:00.310Z", "payload": {} },
              { "type": "call.assigned",   "agentId": "AGT-001", "at": "2026-11-28T22:00:00.318Z", "payload": {} }
            ]
            """);
        var (dispatch, claim) = Segments.From(events);
        Assert.Equal(12, dispatch!.Value, 3);
        Assert.Equal(8, claim!.Value, 3);
    }

    [Fact]
    public void segments_are_null_when_call_was_not_assigned()
    {
        var events = JsonSerializer.Deserialize<JsonElement>("""
            [ { "type": "call.received", "agentId": null, "at": "2026-11-28T22:00:00Z", "payload": {} },
              { "type": "call.no_agent", "agentId": null, "at": "2026-11-28T22:00:00.005Z", "payload": {} } ]
            """);
        Assert.Equal((null, null), Segments.From(events));
    }

    [Fact]
    public void percentile_uses_nearest_rank()
    {
        var sorted = Enumerable.Range(1, 100).Select(i => (double)i).ToArray();
        Assert.Equal(50, Segments.Percentile(sorted, .50));
        Assert.Equal(95, Segments.Percentile(sorted, .95));
        Assert.Equal(99, Segments.Percentile(sorted, .99));
        Assert.Null(Segments.Percentile([], .50));
    }
}

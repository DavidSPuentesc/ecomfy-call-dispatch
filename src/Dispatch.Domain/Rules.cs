namespace Dispatch.Domain;

/// <summary>What the domain needs to know about an agent to decide eligibility.</summary>
public sealed record AgentInfo(
    string Id,
    AgentStatus Status,
    IReadOnlyCollection<string> Campaigns,
    IReadOnlyCollection<string> Products,
    Guid? CurrentCallId);

/// <summary>What the domain needs to know about a call to decide eligibility and expiry.</summary>
public sealed record CallInfo(
    Guid Id,
    string CampaignId,
    string Product,
    CallStatus Status,
    DateTimeOffset? RingExpiresAt);

/// <summary>Ring-all requires availability, no assignment, and exact campaign and product membership.</summary>
public static class Eligibility
{
    public static bool IsEligible(AgentInfo agent, CallInfo call) =>
        agent.Status == AgentStatus.AVAILABLE && agent.CurrentCallId is null &&
        agent.Campaigns.Contains(call.CampaignId, StringComparer.Ordinal) &&
        agent.Products.Contains(call.Product, StringComparer.Ordinal);
}

/// <summary>Ring timing uses supplied instants; expiry wins exactly at the deadline.</summary>
public static class Lifecycle
{
    public static DateTimeOffset RingDeadline(DateTimeOffset ringStartedAt, TimeSpan timeout) => ringStartedAt + timeout;

    public static bool IsExpired(CallInfo call, DateTimeOffset now) =>
        call.Status == CallStatus.RINGING && call.RingExpiresAt is { } deadline && deadline <= now;
}

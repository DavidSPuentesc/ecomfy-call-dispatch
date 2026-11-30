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

/// <summary>Ring-all eligibility: AVAILABLE, no current call, campaign and product match. Implemented in WP1.</summary>
public static class Eligibility
{
    public static bool IsEligible(AgentInfo agent, CallInfo call) => throw new NotImplementedException();
}

/// <summary>Ring timing rules. Expiry wins at exactly ring_expires_at (accept uses '>', sweep uses '<='). Implemented in WP1.</summary>
public static class Lifecycle
{
    public static DateTimeOffset RingDeadline(DateTimeOffset ringStartedAt, TimeSpan timeout) => throw new NotImplementedException();

    public static bool IsExpired(CallInfo call, DateTimeOffset now) => throw new NotImplementedException();
}

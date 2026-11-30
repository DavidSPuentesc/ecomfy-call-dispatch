using System.Text.Json;
using Dispatch.Domain;

namespace Dispatch.Application;

// Inputs of the use cases (docs/02-contracts.md). No timestamps: time comes from IClock.

public sealed record CreateCampaignCommand(string Id, string Name);

/// <param name="Id">Optional; the server generates one when missing.</param>
public sealed record RegisterAgentCommand(
    string? Id,
    string Name,
    IReadOnlyList<string> Campaigns,
    IReadOnlyList<string> Products,
    JsonElement? Profile);

/// <summary>Manual PATCH. BUSY here means manual busy without a call.</summary>
public sealed record SetAgentStatusCommand(string AgentId, AgentStatus Status);

public sealed record HeartbeatCommand(string AgentId);

public sealed record ReceiveCallCommand(
    string Provider,
    string ProviderCallId,
    string From,
    string CampaignId,
    string Product,
    DateTimeOffset? OccurredAt,
    int? ProviderConnectMs);

public sealed record AcceptOfferCommand(Guid CallId, string AgentId);

public sealed record RejectOfferCommand(Guid CallId, string AgentId);

/// <summary>Client confirms it displayed the offer (t4, offer.delivered).</summary>
public sealed record AckOfferCommand(Guid CallId, string AgentId);

/// <summary>Agent finishes an assigned call (end_reason agent_complete).</summary>
public sealed record CompleteCallCommand(Guid CallId, string AgentId);

/// <summary>Provider call.hangup: ABANDONED while ringing, COMPLETED (caller_hangup) after assignment.</summary>
public sealed record HangupCommand(string Provider, string ProviderCallId, DateTimeOffset? OccurredAt);

/// <summary>Provider call.completed (end_reason provider_completed).</summary>
public sealed record ProviderCompletedCommand(string Provider, string ProviderCallId, DateTimeOffset? OccurredAt);

/// <summary>Sweeper ticks carry no data; the repository reads the clock.</summary>
public sealed record ExpireRingingCommand;

public sealed record ReapStaleAgentsCommand;

public sealed record CallQuery(CallStatus? Status, string? CampaignId, int Limit = 100);

public enum ProviderEventType { Incoming, Hangup, Completed }

/// <summary>Provider-neutral webhook event produced by an IProviderEventMapper.</summary>
public sealed record ProviderEvent(
    ProviderEventType Type,
    string ProviderCallId,
    DateTimeOffset? OccurredAt,
    string? From = null,
    string? CampaignId = null,
    string? Product = null,
    int? ProviderConnectMs = null);

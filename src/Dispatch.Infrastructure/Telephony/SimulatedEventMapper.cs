using System.Text.Json;
using Dispatch.Application;

namespace Dispatch.Infrastructure.Telephony;

/// <summary>Maps the simulated provider webhook (docs/02-contracts.md) to a ProviderEvent. No signature to check.</summary>
public sealed class SimulatedEventMapper : IProviderEventMapper
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public string Provider => "simulated";

    public Result<ProviderEvent> Map(string body, IReadOnlyDictionary<string, string> headers)
    {
        Payload? p;
        try { p = JsonSerializer.Deserialize<Payload>(body, Options); }
        catch (JsonException ex) { return Invalid($"Malformed JSON: {ex.Message}"); }

        if (p is null || string.IsNullOrWhiteSpace(p.ProviderCallId)) return Invalid("providerCallId is required.");

        return p.Type switch
        {
            "call.incoming" when string.IsNullOrWhiteSpace(p.From) || string.IsNullOrWhiteSpace(p.CampaignId) || string.IsNullOrWhiteSpace(p.Product)
                => Invalid("from, campaignId and product are required for call.incoming."),
            "call.incoming" when p.ProviderConnectMs < 0
                => Invalid("providerConnectMs cannot be negative."),
            "call.incoming" => Result<ProviderEvent>.Ok(new ProviderEvent(
                ProviderEventType.Incoming, p.ProviderCallId, p.OccurredAt, p.From, p.CampaignId, p.Product, p.ProviderConnectMs)),
            "call.hangup" => Result<ProviderEvent>.Ok(new ProviderEvent(ProviderEventType.Hangup, p.ProviderCallId, p.OccurredAt)),
            "call.completed" => Result<ProviderEvent>.Ok(new ProviderEvent(ProviderEventType.Completed, p.ProviderCallId, p.OccurredAt)),
            _ => Invalid($"Unknown event type '{p.Type}'."),
        };
    }

    private static Result<ProviderEvent> Invalid(string message) => Result<ProviderEvent>.Fail(ErrorCodes.ValidationError, message);

    private sealed record Payload(
        string? Type, string? ProviderCallId, string? From, string? CampaignId, string? Product,
        DateTimeOffset? OccurredAt, int? ProviderConnectMs);
}

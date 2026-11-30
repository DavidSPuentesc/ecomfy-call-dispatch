using System.Text.Json;
using Dispatch.Application;
using Dispatch.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Dispatch.Api;

/// <summary>Request bodies that are not use-case commands as-is (the route carries the other half).</summary>
public sealed record AgentRequest(string AgentId);

public sealed record AgentStatusRequest(AgentStatus Status);

/// <summary>POST /api/agents body; defaults make id and profile optional for the strict binder.</summary>
public sealed record RegisterAgentRequest(
    string Name, IReadOnlyList<string> Campaigns, IReadOnlyList<string> Products, string? Id = null, JsonElement? Profile = null);

/// <summary>REST routes of docs/02-contracts.md. Writes go through IUseCase; reads go straight to the repositories.</summary>
public static class ApiEndpoints
{
    public const int MaxCallLimit = 1000;

    public static void MapDispatchApi(this IEndpointRouteBuilder app, int demoClaimDelayMs)
    {
        var api = app.MapGroup("/api");

        api.MapPost("/campaigns", async (CreateCampaignCommand body,
                [FromServices] IUseCase<CreateCampaignCommand, CampaignDto> useCase, CancellationToken ct) =>
            ApiResults.From(await useCase.ExecuteAsync(body, ct), c => Results.Created($"/api/campaigns/{c.Id}", c)));

        api.MapGet("/campaigns", async ([FromServices] IAgentRepository agents, CancellationToken ct) =>
            Results.Ok(await agents.ListCampaignsAsync(ct)));

        api.MapPost("/agents", async (RegisterAgentRequest body,
                [FromServices] IUseCase<RegisterAgentCommand, AgentDto> useCase, CancellationToken ct) =>
            ApiResults.From(
                await useCase.ExecuteAsync(new RegisterAgentCommand(body.Id, body.Name, body.Campaigns, body.Products, body.Profile), ct),
                a => Results.Created($"/api/agents/{a.Id}", a)));

        api.MapGet("/agents", async ([FromServices] IAgentRepository agents, CancellationToken ct) =>
            Results.Ok(await agents.ListAgentsAsync(ct)));

        api.MapPatch("/agents/{id}/status", async (string id, AgentStatusRequest body,
                [FromServices] IUseCase<SetAgentStatusCommand, AgentStatusChanged> useCase, CancellationToken ct) =>
            ApiResults.From(await useCase.ExecuteAsync(new SetAgentStatusCommand(id, body.Status), ct), Results.Ok));

        api.MapPost("/agents/{id}/heartbeat", async (string id,
                [FromServices] IUseCase<HeartbeatCommand, Unit> useCase, CancellationToken ct) =>
            ApiResults.From(await useCase.ExecuteAsync(new HeartbeatCommand(id), ct), _ => Results.NoContent()));

        api.MapGet("/agents/{id}/snapshot", async (string id, [FromServices] IAgentRepository agents, CancellationToken ct) =>
            await agents.GetSnapshotAsync(id, ct) is { } snapshot
                ? Results.Ok(snapshot)
                : ApiResults.Error(ErrorCodes.NotFound, $"Agent '{id}' does not exist."));

        api.MapPost("/calls/{callId}/accept", async (Guid callId, AgentRequest body, HttpContext http,
            [FromServices] IUseCase<AcceptOfferCommand, AcceptOfferResult> useCase, CancellationToken ct) =>
        {
            if (demoClaimDelayMs > 0)
            {
                // Demo only (never in Production): a naive read, then a wide gap before the claim, so every racer
                // "sees" RINGING. The atomic claim in the database must still pick exactly one winner.
                await http.RequestServices.GetRequiredService<ICallRepository>().GetCallAsync(callId, ct);
                await Task.Delay(demoClaimDelayMs, ct);
            }

            var result = await useCase.ExecuteAsync(new AcceptOfferCommand(callId, body.AgentId), ct);
            return ApiResults.From(result, r => Results.Ok(new { r.CallId, r.AgentId, r.Status, r.AssignedAt }));
        });

        api.MapPost("/calls/{callId}/reject", async (Guid callId, AgentRequest body,
                [FromServices] IUseCase<RejectOfferCommand, RejectOfferResult> useCase, CancellationToken ct) =>
            ApiResults.From(await useCase.ExecuteAsync(new RejectOfferCommand(callId, body.AgentId), ct), Results.Ok));

        api.MapPost("/calls/{callId}/ack", async (Guid callId, AgentRequest body,
                [FromServices] IUseCase<AckOfferCommand, Unit> useCase, CancellationToken ct) =>
            ApiResults.From(await useCase.ExecuteAsync(new AckOfferCommand(callId, body.AgentId), ct), _ => Results.NoContent()));

        api.MapPost("/calls/{callId}/complete", async (Guid callId, AgentRequest body,
                [FromServices] IUseCase<CompleteCallCommand, CallEndedResult> useCase, CancellationToken ct) =>
            ApiResults.From(await useCase.ExecuteAsync(new CompleteCallCommand(callId, body.AgentId), ct), Results.Ok));

        api.MapGet("/calls", async (string? status, string? campaignId, int? limit,
            [FromServices] ICallRepository calls, CancellationToken ct) =>
        {
            CallStatus? parsed = null;
            if (!string.IsNullOrEmpty(status))
            {
                // Names only: Enum.TryParse alone would also accept "3".
                if (!Enum.GetNames<CallStatus>().Contains(status))
                    return ApiResults.Error(ErrorCodes.ValidationError, $"Unknown status '{status}'.");
                parsed = Enum.Parse<CallStatus>(status);
            }

            var take = limit ?? 100;
            if (take is < 1 or > MaxCallLimit)
                return ApiResults.Error(ErrorCodes.ValidationError, $"limit must be between 1 and {MaxCallLimit}.");

            return Results.Ok(await calls.ListCallsAsync(new CallQuery(parsed, campaignId, take), ct));
        });

        api.MapGet("/calls/{callId}", async (Guid callId, [FromServices] ICallRepository calls, CancellationToken ct) =>
            await calls.GetCallAsync(callId, ct) is { } call
                ? Results.Ok(call)
                : ApiResults.Error(ErrorCodes.NotFound, $"Call '{callId}' does not exist."));

        api.MapGet("/calls/{callId}/events", async (Guid callId, [FromServices] ICallRepository calls, CancellationToken ct) =>
        {
            var events = await calls.GetEventsAsync(callId, ct);
            // Every real call has at least call.received, so an empty list only needs the existence check.
            if (events.Count == 0 && await calls.GetCallAsync(callId, ct) is null)
                return ApiResults.Error(ErrorCodes.NotFound, $"Call '{callId}' does not exist.");
            return Results.Ok(events);
        });

        api.MapGet("/metrics/snapshot", async ([FromServices] ICallRepository calls, CancellationToken ct) =>
            Results.Ok(await calls.GetMetricsAsync(ct)));
    }
}

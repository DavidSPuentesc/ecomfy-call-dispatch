using Dispatch.Application;
using Microsoft.AspNetCore.Mvc;

namespace Dispatch.Api;

/// <summary>POST /api/webhooks/telephony/{provider}: provider payload -> IProviderEventMapper -> use case.</summary>
public static class WebhookEndpoints
{
    public static void MapTelephonyWebhooks(this IEndpointRouteBuilder app)
    {
        app.MapPost("/api/webhooks/telephony/{provider}", async (string provider, HttpRequest request,
            [FromServices] IEnumerable<IProviderEventMapper> mappers, ILoggerFactory loggers, CancellationToken ct) =>
        {
            var mapper = mappers.FirstOrDefault(m => string.Equals(m.Provider, provider, StringComparison.OrdinalIgnoreCase));
            if (mapper is null) return ApiResults.Error(ErrorCodes.NotFound, $"Unknown telephony provider '{provider}'.");

            using var reader = new StreamReader(request.Body);
            var body = await reader.ReadToEndAsync(ct);
            var headers = request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase);

            var mapped = mapper.Map(body, headers);
            if (!mapped.IsSuccess) return ApiResults.Error(mapped.Error!);
            var e = mapped.Value!;
            var services = request.HttpContext.RequestServices;

            switch (e.Type)
            {
                case ProviderEventType.Incoming:
                    var command = new ReceiveCallCommand(mapper.Provider, e.ProviderCallId, e.From!, e.CampaignId!, e.Product!, e.OccurredAt, e.ProviderConnectMs);
                    var received = await services.GetRequiredService<IUseCase<ReceiveCallCommand, ReceiveCallResult>>().ExecuteAsync(command, ct);
                    // A provider retry is not an error: 200 with the original callId.
                    return ApiResults.From(received, r => Results.Json(new { r.CallId, r.Status, r.Duplicate },
                        statusCode: r.Duplicate ? StatusCodes.Status200OK : StatusCodes.Status201Created));

                case ProviderEventType.Hangup:
                    var hangup = await services.GetRequiredService<IUseCase<HangupCommand, CallEndedResult>>()
                        .ExecuteAsync(new HangupCommand(mapper.Provider, e.ProviderCallId, e.OccurredAt), ct);
                    return Ended(hangup, e, loggers);

                default:
                    var completed = await services.GetRequiredService<IUseCase<ProviderCompletedCommand, CallEndedResult>>()
                        .ExecuteAsync(new ProviderCompletedCommand(mapper.Provider, e.ProviderCallId, e.OccurredAt), ct);
                    return Ended(completed, e, loggers);
            }
        });
    }

    // Contract: hangup/completed for an unknown call -> 202, logged and ignored.
    private static IResult Ended(Result<CallEndedResult> result, ProviderEvent e, ILoggerFactory loggers)
    {
        if (result.Error?.Code != ErrorCodes.NotFound) return ApiResults.From(result, Results.Ok);
        loggers.CreateLogger("Dispatch.Webhooks").LogInformation("Ignored {Type} for unknown provider call {ProviderCallId}", e.Type, e.ProviderCallId);
        return Results.Accepted();
    }
}

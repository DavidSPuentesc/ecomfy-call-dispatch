using System.Text.Json.Serialization;
using Dispatch.Api;
using Dispatch.Application;
using Dispatch.Infrastructure;
using Dispatch.Infrastructure.Postgres;
using Dispatch.Infrastructure.Realtime;
using Dispatch.Infrastructure.Telephony;

// Composition root.
var builder = WebApplication.CreateBuilder(args);

// Demo-only race window (docs/03-test-plan.md, "Demo de la defensa"). Refused outright in Production.
var demoClaimDelayMs = builder.Configuration.GetValue("Dispatch:Demo:ArtificialClaimDelayMs", 0);
if (demoClaimDelayMs > 0 && builder.Environment.IsProduction())
    throw new InvalidOperationException("Dispatch:Demo:ArtificialClaimDelayMs must be 0 in Production.");

builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton(builder.Configuration.GetSection("Dispatch").Get<DispatchOptions>() ?? new DispatchOptions());
builder.Services
    .AddPostgresInfrastructure(builder.Configuration)
    .AddRealtime(builder.Configuration)
    .AddTelephony(builder.Configuration);
// Use cases: stateless, scoped per request. Endpoints resolve them by IUseCase<TCommand, TResult>.
var useCases = builder.Services;
useCases.AddScoped<IUseCase<CreateCampaignCommand, CampaignDto>, CreateCampaign>();
useCases.AddScoped<IUseCase<RegisterAgentCommand, AgentDto>, RegisterAgent>();
useCases.AddScoped<IUseCase<SetAgentStatusCommand, AgentStatusChanged>, SetAgentStatus>();
useCases.AddScoped<IUseCase<HeartbeatCommand, Unit>, RecordHeartbeat>();
useCases.AddScoped<IUseCase<ReceiveCallCommand, ReceiveCallResult>, ReceiveCall>();
useCases.AddScoped<IUseCase<AcceptOfferCommand, AcceptOfferResult>, AcceptOffer>();
useCases.AddScoped<IUseCase<RejectOfferCommand, RejectOfferResult>, RejectOffer>();
useCases.AddScoped<IUseCase<AckOfferCommand, Unit>, AckOffer>();
useCases.AddScoped<IUseCase<HangupCommand, CallEndedResult>, HangupCall>();
useCases.AddScoped<IUseCase<CompleteCallCommand, CallEndedResult>, CompleteCall>();
useCases.AddScoped<IUseCase<ProviderCompletedCommand, CallEndedResult>, CompleteCall>();
// The sweeps are only run by SweeperHostedService, through SweeperService (concrete types, no HTTP route).
useCases.AddScoped<ExpireRinging>();
useCases.AddScoped<ReapStaleAgents>();
useCases.AddScoped<SweeperService>();
builder.Services.AddHostedService<SweeperHostedService>();

builder.Services.ConfigureHttpJsonOptions(o =>
{
    // Enums travel as their names (NO_AGENT_AVAILABLE); "1" is not a status.
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    // A missing or null required field fails binding -> 400 VALIDATION_ERROR, before any use case runs.
    o.SerializerOptions.RespectNullableAnnotations = true;
    o.SerializerOptions.RespectRequiredConstructorParameters = true;
});
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);

var app = builder.Build();

// Binding failures (bad JSON, wrong types, missing fields) become the contract's error body instead of ProblemDetails.
app.Use(async (http, next) =>
{
    try { await next(http); }
    catch (BadHttpRequestException ex) when (!http.Response.HasStarted)
    {
        await ApiResults.Error(ErrorCodes.ValidationError, ex.InnerException?.Message ?? ex.Message).ExecuteAsync(http);
    }
});

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));
app.MapDispatchApi(demoClaimDelayMs);
app.MapTelephonyWebhooks();
app.MapStreams();
if (app.Environment.IsDevelopment()) app.MapDevEndpoints();

app.Run();

// Lets WebApplicationFactory<Program> find the entry point in integration tests.
public partial class Program;

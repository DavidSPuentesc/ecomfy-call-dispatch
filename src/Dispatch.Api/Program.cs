using Dispatch.Application;
using Dispatch.Infrastructure;
using Dispatch.Infrastructure.Postgres;
using Dispatch.Infrastructure.Realtime;
using Dispatch.Infrastructure.Telephony;

// Composition root. Endpoints and the sweeper hosted service are added by WP4.
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<IClock, SystemClock>();
builder.Services.AddSingleton(builder.Configuration.GetSection("Dispatch").Get<DispatchOptions>() ?? new DispatchOptions());
builder.Services
    .AddPostgresInfrastructure(builder.Configuration)
    .AddRealtime(builder.Configuration)
    .AddTelephony(builder.Configuration);

var app = builder.Build();

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.Run();

// Lets WebApplicationFactory<Program> find the entry point in integration tests.
public partial class Program;

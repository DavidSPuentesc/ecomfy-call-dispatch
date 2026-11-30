using System.Net;
using System.Text;
using Dispatch.Application;
using Dispatch.Domain;

namespace Dispatch.Integration.Tests.Api;

public sealed class EndpointTests
{
    private static readonly Guid CallId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly DateTimeOffset T = new(2026, 11, 28, 22, 0, 5, TimeSpan.Zero);

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    [Fact]
    public async Task post_campaign_returns_201_with_body()
    {
        using var f = new ApiFactory();
        f.UseCases.On<CreateCampaignCommand, CampaignDto>(c => Result<CampaignDto>.Ok(new CampaignDto(c.Id, c.Name)));

        var response = await f.CreateClient().PostAsync("/api/campaigns", Json("""{ "id": "HEALTH_INSURANCE", "name": "Health insurance" }"""));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("/api/campaigns/HEALTH_INSURANCE", response.Headers.Location?.ToString());
        Assert.Equal("Health insurance", (await response.JsonAsync()).GetProperty("name").GetString());
    }

    [Theory]
    [InlineData("/api/campaigns", """{ "id": "X" }""")]                       // missing name
    [InlineData("/api/campaigns", """{ "id": "X", "name": null }""")]         // null for a required field
    [InlineData("/api/campaigns", """{ not json""")]
    [InlineData("/api/agents", """{ "name": "A", "products": [] }""")]        // missing campaigns
    [InlineData("/api/calls/not-a-guid/accept", """{ "agentId": "AGT-001" }""")]
    [InlineData("/api/calls/11111111-1111-1111-1111-111111111111/accept", "{}")]
    public async Task invalid_payload_returns_400_VALIDATION_ERROR_before_any_use_case(string url, string body)
    {
        using var f = new ApiFactory();

        var response = await f.CreateClient().PostAsync(url, Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, await response.ErrorCodeAsync());
        Assert.Empty(f.UseCases.Received);
    }

    [Fact]
    public async Task accept_success_returns_contract_shape()
    {
        using var f = new ApiFactory();
        f.UseCases.On<AcceptOfferCommand, AcceptOfferResult>(c =>
            Result<AcceptOfferResult>.Ok(new AcceptOfferResult(c.CallId, c.AgentId, CallStatus.ASSIGNED, T, ["AGT-002"], [])));

        var response = await f.CreateClient().PostAsync($"/api/calls/{CallId}/accept", Json("""{ "agentId": "AGT-001" }"""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.JsonAsync();
        Assert.Equal(CallId, json.GetProperty("callId").GetGuid());
        Assert.Equal("AGT-001", json.GetProperty("agentId").GetString());
        Assert.Equal("ASSIGNED", json.GetProperty("status").GetString());
        Assert.Equal(T, json.GetProperty("assignedAt").GetDateTimeOffset());
        Assert.False(json.TryGetProperty("loserAgentIds", out _)); // internal detail, not in the contract
        Assert.Equal(new AcceptOfferCommand(CallId, "AGT-001"), f.UseCases.Single<AcceptOfferCommand>());
    }

    [Theory]
    [InlineData(ErrorCodes.ValidationError, 400)]
    [InlineData(ErrorCodes.NotFound, 404)]
    [InlineData(ErrorCodes.AlreadyTaken, 409)]
    [InlineData(ErrorCodes.CallExpired, 409)]
    [InlineData(ErrorCodes.OfferNotPending, 409)]
    [InlineData(ErrorCodes.AgentNotAvailable, 409)]
    [InlineData(ErrorCodes.InvalidTransition, 409)]
    [InlineData(ErrorCodes.RetryExhausted, 503)]
    public async Task use_case_error_codes_map_to_contract_http_status(string code, int status)
    {
        using var f = new ApiFactory();
        f.UseCases.On<AcceptOfferCommand, AcceptOfferResult>(_ => Result<AcceptOfferResult>.Fail(code, "nope"));

        var response = await f.CreateClient().PostAsync($"/api/calls/{CallId}/accept", Json("""{ "agentId": "AGT-001" }"""));

        Assert.Equal(status, (int)response.StatusCode);
        var error = (await response.JsonAsync()).GetProperty("error");
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal("nope", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task offer_and_presence_routes_return_contract_status_codes()
    {
        using var f = new ApiFactory();
        f.UseCases.On<RejectOfferCommand, RejectOfferResult>(c => Result<RejectOfferResult>.Ok(new RejectOfferResult(c.CallId, c.AgentId, T)));
        f.UseCases.On<AckOfferCommand, Unit>(_ => Result<Unit>.Ok(default));
        f.UseCases.On<CompleteCallCommand, CallEndedResult>(c =>
            Result<CallEndedResult>.Ok(new CallEndedResult(c.CallId, CallStatus.COMPLETED, true, c.AgentId, [], T)));
        f.UseCases.On<HeartbeatCommand, Unit>(_ => Result<Unit>.Ok(default));
        var client = f.CreateClient();
        var body = """{ "agentId": "AGT-001" }""";

        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/api/calls/{CallId}/reject", Json(body))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/calls/{CallId}/ack", Json(body))).StatusCode);
        var complete = await client.PostAsync($"/api/calls/{CallId}/complete", Json(body));
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Assert.Equal("COMPLETED", (await complete.JsonAsync()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/agents/AGT-001/heartbeat", null)).StatusCode);
        Assert.Equal(new HeartbeatCommand("AGT-001"), f.UseCases.Single<HeartbeatCommand>());
    }

    [Theory]
    [InlineData("""{ "status": "SLEEPING" }""")]
    [InlineData("""{ "status": 1 }""")]
    [InlineData("""{ }""")]
    public async Task patch_status_rejects_unknown_status(string body)
    {
        using var f = new ApiFactory();

        var response = await f.CreateClient().PatchAsync("/api/agents/AGT-001/status", Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, await response.ErrorCodeAsync());
    }

    [Fact]
    public async Task patch_status_passes_route_id_and_status_to_use_case()
    {
        using var f = new ApiFactory();
        f.UseCases.On<SetAgentStatusCommand, AgentStatusChanged>(c =>
            Result<AgentStatusChanged>.Ok(new AgentStatusChanged(c.AgentId, c.Status, null, [])));

        var response = await f.CreateClient().PatchAsync("/api/agents/AGT-001/status", Json("""{ "status": "AVAILABLE" }"""));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new SetAgentStatusCommand("AGT-001", AgentStatus.AVAILABLE), f.UseCases.Single<SetAgentStatusCommand>());
        Assert.Equal("AVAILABLE", (await response.JsonAsync()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task register_agent_without_id_is_valid_and_returns_201()
    {
        using var f = new ApiFactory();
        f.UseCases.On<RegisterAgentCommand, AgentDto>(c => Result<AgentDto>.Ok(TestData.Agent(c.Id ?? "AGT-GEN")));

        var response = await f.CreateClient().PostAsync("/api/agents",
            Json("""{ "name": "Agent 01", "campaigns": ["HEALTH_INSURANCE"], "products": ["MEDICARE"], "profile": { "lang": "es" } }"""));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var command = f.UseCases.Single<RegisterAgentCommand>();
        Assert.Null(command.Id);
        Assert.Equal("es", command.Profile!.Value.GetProperty("lang").GetString());
    }

    [Fact]
    public async Task list_calls_passes_filters_and_validates_them()
    {
        using var f = new ApiFactory();
        f.Calls.CallList.Add(TestData.Call(CallId));
        var client = f.CreateClient();

        var ok = await client.GetAsync("/api/calls?status=RINGING&campaignId=HEALTH_INSURANCE&limit=5");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(new CallQuery(CallStatus.RINGING, "HEALTH_INSURANCE", 5), f.Calls.LastQuery);
        Assert.Equal("RINGING", (await ok.JsonAsync())[0].GetProperty("status").GetString());

        await client.GetAsync("/api/calls");
        Assert.Equal(new CallQuery(null, null, 100), f.Calls.LastQuery);

        foreach (var bad in new[] { "status=PARTY", "status=1", "limit=0", "limit=1001", "limit=abc" })
        {
            var response = await client.GetAsync($"/api/calls?{bad}");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal(ErrorCodes.ValidationError, await response.ErrorCodeAsync());
        }
    }

    [Fact]
    public async Task reads_return_404_NOT_FOUND_for_unknown_ids()
    {
        using var f = new ApiFactory();
        var client = f.CreateClient();

        foreach (var url in new[] { $"/api/calls/{CallId}", $"/api/calls/{CallId}/events", "/api/agents/NOPE/snapshot", "/api/stream/agents/NOPE" })
        {
            var response = await client.GetAsync(url);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(ErrorCodes.NotFound, await response.ErrorCodeAsync());
        }
    }

    [Fact]
    public async Task reads_return_repository_data_in_camelCase()
    {
        using var f = new ApiFactory();
        f.Calls.CallList.Add(TestData.Call(CallId));
        f.Agents.AgentList.Add(TestData.Agent("AGT-001"));
        f.Agents.CampaignList.Add(new CampaignDto("HEALTH_INSURANCE", "Health insurance"));
        f.Calls.Metrics = f.Calls.Metrics with { Incoming = 7, P95AssignmentMs = 12.5 };
        var client = f.CreateClient();

        Assert.Equal("SIM-1", (await (await client.GetAsync($"/api/calls/{CallId}")).JsonAsync()).GetProperty("providerCallId").GetString());
        var agents = await (await client.GetAsync("/api/agents")).JsonAsync();
        Assert.Equal("AVAILABLE", agents[0].GetProperty("status").GetString());
        Assert.Equal("Health insurance", (await (await client.GetAsync("/api/campaigns")).JsonAsync())[0].GetProperty("name").GetString());
        var snapshot = await (await client.GetAsync("/api/agents/AGT-001/snapshot")).JsonAsync();
        Assert.Equal("AGT-001", snapshot.GetProperty("agent").GetProperty("id").GetString());
        var metrics = await (await client.GetAsync("/api/metrics/snapshot")).JsonAsync();
        Assert.Equal(7, metrics.GetProperty("incoming").GetInt32());
        Assert.Equal(12.5, metrics.GetProperty("p95AssignmentMs").GetDouble());
    }

    [Fact]
    public async Task call_events_are_listed_for_a_known_call()
    {
        using var f = new ApiFactory();
        f.Calls.Events[CallId] = [new CallEventDto(1, CallId, null, EventTypes.CallReceived, T, System.Text.Json.JsonDocument.Parse("{}").RootElement)];

        var response = await f.CreateClient().GetAsync($"/api/calls/{CallId}/events");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("call.received", (await response.JsonAsync())[0].GetProperty("type").GetString());
    }
}

using System.Net;
using System.Text;
using Dispatch.Application;
using Dispatch.Domain;
using Dispatch.Infrastructure.Telephony;

namespace Dispatch.Integration.Tests.Api;

public sealed class WebhookTests
{
    private const string Url = "/api/webhooks/telephony/simulated";
    private const string Incoming = """
        { "type": "call.incoming", "providerCallId": "SIM-000123", "from": "+13055550123",
          "campaignId": "HEALTH_INSURANCE", "product": "MEDICARE",
          "occurredAt": "2026-11-28T22:00:00Z", "providerConnectMs": 180 }
        """;
    private static readonly Guid CallId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    [Fact]
    public async Task incoming_returns_201_and_a_repeat_returns_200_duplicate_with_same_callId()
    {
        using var f = new ApiFactory();
        var seen = new HashSet<string>();
        f.UseCases.On<ReceiveCallCommand, ReceiveCallResult>(c =>
            Result<ReceiveCallResult>.Ok(new ReceiveCallResult(CallId, CallStatus.RINGING, !seen.Add(c.ProviderCallId), null, [])));
        var client = f.CreateClient();

        var first = await client.PostAsync(Url, Json(Incoming));
        var repeat = await client.PostAsync(Url, Json(Incoming));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstJson = await first.JsonAsync();
        Assert.Equal(CallId, firstJson.GetProperty("callId").GetGuid());
        Assert.Equal("RINGING", firstJson.GetProperty("status").GetString());
        Assert.False(firstJson.GetProperty("duplicate").GetBoolean());

        Assert.Equal(HttpStatusCode.OK, repeat.StatusCode);
        var repeatJson = await repeat.JsonAsync();
        Assert.True(repeatJson.GetProperty("duplicate").GetBoolean());
        Assert.Equal(CallId, repeatJson.GetProperty("callId").GetGuid());

        var command = f.UseCases.Received.OfType<ReceiveCallCommand>().First();
        Assert.Equal(new ReceiveCallCommand("simulated", "SIM-000123", "+13055550123", "HEALTH_INSURANCE", "MEDICARE",
            new DateTimeOffset(2026, 11, 28, 22, 0, 0, TimeSpan.Zero), 180), command);
    }

    [Fact]
    public async Task hangup_and_completed_reach_their_use_cases()
    {
        using var f = new ApiFactory();
        f.UseCases.On<HangupCommand, CallEndedResult>(_ =>
            Result<CallEndedResult>.Ok(new CallEndedResult(CallId, CallStatus.ABANDONED, true, null, ["AGT-1"], null)));
        f.UseCases.On<ProviderCompletedCommand, CallEndedResult>(_ =>
            Result<CallEndedResult>.Ok(new CallEndedResult(CallId, CallStatus.COMPLETED, true, "AGT-1", [], null)));
        var client = f.CreateClient();

        var hangup = await client.PostAsync(Url, Json("""{ "type": "call.hangup", "providerCallId": "SIM-1" }"""));
        var completed = await client.PostAsync(Url, Json("""{ "type": "call.completed", "providerCallId": "SIM-1" }"""));

        Assert.Equal(HttpStatusCode.OK, hangup.StatusCode);
        Assert.Equal("ABANDONED", (await hangup.JsonAsync()).GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.OK, completed.StatusCode);
        Assert.Equal(new HangupCommand("simulated", "SIM-1", null), f.UseCases.Single<HangupCommand>());
        Assert.Equal(new ProviderCompletedCommand("simulated", "SIM-1", null), f.UseCases.Single<ProviderCompletedCommand>());
    }

    [Theory]
    [InlineData("call.hangup")]
    [InlineData("call.completed")]
    public async Task end_events_for_unknown_call_return_202(string type)
    {
        using var f = new ApiFactory();
        f.UseCases.On<HangupCommand, CallEndedResult>(_ => Result<CallEndedResult>.Fail(ErrorCodes.NotFound, "unknown"));
        f.UseCases.On<ProviderCompletedCommand, CallEndedResult>(_ => Result<CallEndedResult>.Fail(ErrorCodes.NotFound, "unknown"));

        var response = await f.CreateClient().PostAsync(Url, Json($$"""{ "type": "{{type}}", "providerCallId": "SIM-404" }"""));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
    }

    [Fact]
    public async Task unknown_provider_is_404_and_bad_payload_is_400()
    {
        using var f = new ApiFactory();
        var client = f.CreateClient();

        var unknown = await client.PostAsync("/api/webhooks/telephony/twilio", Json(Incoming));
        var bad = await client.PostAsync(Url, Json("""{ "type": "call.incoming", "providerCallId": "SIM-1" }"""));

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, await bad.ErrorCodeAsync());
        Assert.Empty(f.UseCases.Received);
    }

    [Theory]
    [InlineData("""{ not json""")]
    [InlineData("""null""")]
    [InlineData("""{ "type": "call.incoming" }""")]
    [InlineData("""{ "type": "call.ringing", "providerCallId": "SIM-1" }""")]
    [InlineData("""{ "type": "call.incoming", "providerCallId": "SIM-1", "from": "+1", "campaignId": "C", "product": "P", "providerConnectMs": -5 }""")]
    public void simulated_mapper_rejects_invalid_payloads(string body)
    {
        var result = new SimulatedEventMapper().Map(body, new Dictionary<string, string>());

        Assert.False(result.IsSuccess);
        Assert.Equal(ErrorCodes.ValidationError, result.Error!.Code);
    }

    [Fact]
    public void simulated_mapper_maps_incoming_fields()
    {
        var result = new SimulatedEventMapper().Map(Incoming, new Dictionary<string, string>());

        Assert.True(result.IsSuccess);
        Assert.Equal(new ProviderEvent(ProviderEventType.Incoming, "SIM-000123",
            new DateTimeOffset(2026, 11, 28, 22, 0, 0, TimeSpan.Zero), "+13055550123", "HEALTH_INSURANCE", "MEDICARE", 180), result.Value);
    }

    [Fact]
    public async Task simulated_provider_records_actions()
    {
        var provider = new SimulatedProvider(TimeSpan.Zero);

        await provider.RingAgentAsync("SIM-1", "AGT-1", CancellationToken.None);
        await provider.ConnectAsync("SIM-1", "AGT-1", CancellationToken.None);
        await provider.HangupAsync("SIM-1", CancellationToken.None);

        Assert.Equal(["ring SIM-1 AGT-1", "connect SIM-1 AGT-1", "hangup SIM-1"], provider.Actions);
    }
}

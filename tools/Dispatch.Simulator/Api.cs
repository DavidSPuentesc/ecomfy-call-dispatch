using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Dispatch.Simulator;

internal sealed class Api(Uri baseUri, int streams) : IDisposable
{
    // Unbounded, 500 simultaneous webhooks exhaust Windows ephemeral ports. Each SSE stream holds one connection,
    // so requests get 100 connections (the server's DB pool size) on top of the streams.
    private readonly HttpClient http = new(new SocketsHttpHandler { MaxConnectionsPerServer = streams + 100 })
        { BaseAddress = baseUri, Timeout = TimeSpan.FromSeconds(120) };
    public async Task<JsonElement> Get(string path, CancellationToken ct)
    {
        using var response = await http.GetAsync(path, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<JsonElement>(ct);
    }
    public async Task<(HttpStatusCode Status, JsonElement Body)> Send(string path, object body, CancellationToken ct, HttpMethod? method = null)
    {
        using var request = new HttpRequestMessage(method ?? HttpMethod.Post, path) { Content = JsonContent.Create(body) };
        using var response = await http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);
        return (response.StatusCode, string.IsNullOrWhiteSpace(text) ? default : JsonSerializer.Deserialize<JsonElement>(text));
    }
    public async Task Stream(string agentId, Func<string, JsonElement, Task> receive, TaskCompletionSource ready, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/stream/agents/{Uri.EscapeDataString(agentId)}");
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        response.EnsureSuccessStatusCode();
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(ct));
        string type = "message";
        var data = new List<string>();
        while (await reader.ReadLineAsync(ct) is { } line)
        {
            if (line.Length == 0)
            {
                if (data.Count > 0)
                {
                    var json = JsonSerializer.Deserialize<JsonElement>(string.Join('\n', data));
                    await receive(type, json);
                    if (type == "snapshot") ready.TrySetResult();
                }
                type = "message";
                data.Clear();
            }
            else if (line.StartsWith("event:", StringComparison.Ordinal)) type = line[6..].TrimStart();
            else if (line.StartsWith("data:", StringComparison.Ordinal)) data.Add(line[5..].TrimStart());
        }
        throw new IOException("SSE stream closed.");
    }
    public void Dispose() => http.Dispose();
    public static void Require((HttpStatusCode Status, JsonElement Body) response)
    {
        if ((int)response.Status is < 200 or >= 300) throw new HttpRequestException($"HTTP {(int)response.Status}: {response.Body}");
    }
}

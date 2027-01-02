using System.Net;
using System.Text.Json.Nodes;
using AgentHarness;

await Tests.RunAsync();

static class Tests
{
    public static async Task RunAsync()
    {
        await ToolRoundAndHistory();
        await FailedTurnDoesNotSaveHistory();
        await BadArgumentsGoToModel();
        await HttpRequestsAndErrors();
        ToolErrors();
        Console.WriteLine("All C# agent tests passed.");
    }

    private static async Task ToolRoundAndHistory()
    {
        var client = new FakeClient(
            """{"role":"assistant","tool_calls":[{"function":{"name":"calculate","arguments":{"operation":"multiply","a":23,"b":17}}}]}""",
            """{"role":"assistant","content":"391"}""",
            """{"role":"assistant","content":"Hello again"}""");
        var agent = new Agent(client);
        Equal("391", await agent.RunTurnAsync("Calculate"));
        Equal(391.0, JsonNode.Parse((string)client.Requests[1][^1]!["content"]!)!["result"]!.GetValue<double>());
        Equal("Hello again", await agent.RunTurnAsync("Hi again"));
        Equal("Calculate", (string)client.Requests[2][0]!["content"]!);
    }

    private static async Task FailedTurnDoesNotSaveHistory()
    {
        const string call = """{"role":"assistant","tool_calls":[{"function":{"name":"current_utc_time","arguments":{}}}]}""";
        var client = new FakeClient("""{"role":"assistant","content":"Earlier"}""", call, call,
            """{"role":"assistant","content":"Recovered"}""");
        var agent = new Agent(client);
        await agent.RunTurnAsync("First");
        await ThrowsAsync<AgentException>(() => agent.RunTurnAsync("Fail", 1), "Maximum tool rounds");
        Equal("Recovered", await agent.RunTurnAsync("Next"));
        Equal(3, client.Requests[^1].Count);
        Equal("Next", (string)client.Requests[^1][^1]!["content"]!);
    }

    private static async Task BadArgumentsGoToModel()
    {
        var client = new FakeClient(
            """{"role":"assistant","tool_calls":[{"function":{"name":"calculate","arguments":"not json"}}]}""",
            """{"role":"assistant","content":"Sorry"}""");
        await new Agent(client).RunTurnAsync("Calculate");
        var result = JsonNode.Parse((string)client.Requests[1][^1]!["content"]!);
        Assert(result!["error"] is not null, "Expected tool error");
    }

    private static async Task HttpRequestsAndErrors()
    {
        var handler = new FakeHandler();
        using var http = new HttpClient(handler);
        var client = new OllamaClient(http, new Uri("http://localhost:11434/"), "model");
        handler.Response = """{"message":{"role":"assistant","content":"Hello"}}""";
        Equal("Hello", (string)(await client.ChatAsync([]))["content"]!);
        Equal("http://localhost:11434/api/chat", handler.Url);
        var body = JsonNode.Parse(handler.Body!)!;
        Equal("model", (string)body["model"]!);
        Equal(false, (bool)body["stream"]!);
        Equal(2, body["tools"]!.AsArray().Count);
        handler.Status = HttpStatusCode.NotFound;
        await ThrowsAsync<AgentException>(() => client.ChatAsync([]), "HTTP 404");
        handler.Status = HttpStatusCode.OK;
        handler.Response = "bad json";
        await ThrowsAsync<AgentException>(() => client.ChatAsync([]), "invalid JSON");
        handler.Response = "{}";
        await ThrowsAsync<AgentException>(() => client.ChatAsync([]), "invalid chat response");
    }

    private static void ToolErrors()
    {
        Assert(Tools.Execute("calculate", JsonNode.Parse("""{"a":1,"b":0,"operation":"divide"}"""))["error"] is not null, "Division by zero");
        Assert(Tools.Execute("calculate", JsonNode.Parse("""{"a":true,"b":1,"operation":"add"}"""))["error"] is not null, "Boolean input");
        Assert(Tools.Execute("other", new JsonObject())["error"] is not null, "Unknown tool");
        Assert(Tools.Execute("current_utc_time", new JsonObject())["time"] is not null, "UTC time");
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Equal<T>(T expected, T actual) where T : notnull =>
        Assert(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected {expected}, got {actual}");

    private static async Task ThrowsAsync<T>(Func<Task> action, string message) where T : Exception
    {
        try { await action(); }
        catch (T exc)
        {
            Assert(exc.Message.Contains(message, StringComparison.Ordinal), $"Unexpected exception: {exc.Message}");
            return;
        }
        throw new Exception($"Expected {typeof(T).Name}");
    }

    private sealed class FakeClient(params string[] responses) : IChatClient
    {
        private readonly Queue<string> responses = new(responses);
        public List<JsonArray> Requests { get; } = [];
        public Task<JsonObject> ChatAsync(JsonArray messages, CancellationToken cancellationToken = default)
        {
            Requests.Add((JsonArray)messages.DeepClone());
            return Task.FromResult(JsonNode.Parse(responses.Dequeue())!.AsObject());
        }
    }

    private sealed class FakeHandler : HttpMessageHandler
    {
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public string Response { get; set; } = "";
        public string? Url { get; private set; }
        public string? Body { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri!.ToString();
            Body = await request.Content!.ReadAsStringAsync(cancellationToken);
            return new HttpResponseMessage(Status) { Content = new StringContent(Response) };
        }
    }
}

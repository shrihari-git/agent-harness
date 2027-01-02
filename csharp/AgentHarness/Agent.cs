using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentHarness;

public sealed class AgentException(string message, Exception? inner = null) : Exception(message, inner);

public interface IChatClient
{
    Task<JsonObject> ChatAsync(JsonArray messages, CancellationToken cancellationToken = default);
}

public sealed class Agent(IChatClient client)
{
    private readonly JsonArray history = [];

    public async Task<string> RunTurnAsync(string prompt, int maxToolRounds = 5, CancellationToken cancellationToken = default)
    {
        if (maxToolRounds < 0)
            throw new ArgumentOutOfRangeException(nameof(maxToolRounds));

        var turn = (JsonArray)history.DeepClone();
        turn.Add(new JsonObject { ["role"] = "user", ["content"] = prompt });
        for (var round = 0; round <= maxToolRounds; round++)
        {
            var message = await client.ChatAsync(turn, cancellationToken);
            JsonNode? callsNode = message["tool_calls"];
            if (callsNode is not null && callsNode is not JsonArray)
                throw new AgentException("Ollama returned invalid tool calls.");
            var calls = callsNode as JsonArray;
            turn.Add(message.DeepClone());
            if (calls is null || calls.Count == 0)
            {
                if (!TryGetString(message["content"], out var content))
                    throw new AgentException("Ollama returned an invalid assistant message.");
                history.Clear();
                foreach (var item in turn)
                    history.Add(item?.DeepClone());
                return content;
            }

            if (round == maxToolRounds)
                throw new AgentException("Maximum tool rounds exceeded.");
            foreach (var call in calls)
            {
                if (call is not JsonObject callObject ||
                    callObject["function"] is not JsonObject function ||
                    !TryGetString(function["name"], out var name))
                    throw new AgentException("Ollama returned an invalid tool call.");

                JsonNode? arguments = function["arguments"];
                if (TryGetString(arguments, out var encodedArguments))
                {
                    try { arguments = JsonNode.Parse(encodedArguments); }
                    catch (JsonException) { arguments = null; }
                }
                var result = Tools.Execute(name, arguments);
                turn.Add(new JsonObject
                {
                    ["role"] = "tool",
                    ["tool_name"] = name,
                    ["content"] = result.ToJsonString()
                });
            }
        }
        throw new AgentException("Maximum tool rounds exceeded.");
    }

    internal static bool TryGetString(JsonNode? node, out string value)
    {
        if (node is JsonValue json && json.TryGetValue<string>(out var text) && text is not null)
        {
            value = text;
            return true;
        }
        value = "";
        return false;
    }
}

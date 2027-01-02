using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AgentHarness;

public sealed class OllamaClient(HttpClient httpClient, Uri server, string model) : IChatClient
{
    private readonly Uri endpoint = new(server.AbsoluteUri.TrimEnd('/') + "/api/chat");

    public async Task<JsonObject> ChatAsync(JsonArray messages, CancellationToken cancellationToken = default)
    {
        var body = new JsonObject
        {
            ["model"] = model,
            ["messages"] = messages.DeepClone(),
            ["tools"] = Tools.Definitions(),
            ["stream"] = false
        };
        try
        {
            using var response = await httpClient.PostAsJsonAsync(endpoint, body, cancellationToken);
            if (!response.IsSuccessStatusCode)
                throw new AgentException($"Ollama returned HTTP {(int)response.StatusCode}. Check the model and server.");
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            var data = await JsonNode.ParseAsync(stream, cancellationToken: cancellationToken);
            if (data is not JsonObject obj || obj["message"] is not JsonObject message)
                throw new AgentException("Ollama returned an invalid chat response.");
            return message;
        }
        catch (JsonException exc)
        {
            throw new AgentException("Ollama returned invalid JSON.", exc);
        }
        catch (HttpRequestException exc)
        {
            throw new AgentException($"Could not reach Ollama: {exc.Message}", exc);
        }
        catch (OperationCanceledException exc) when (!cancellationToken.IsCancellationRequested)
        {
            throw new AgentException("Could not reach Ollama: request timed out.", exc);
        }
        catch (IOException exc)
        {
            throw new AgentException($"Could not reach Ollama: {exc.Message}", exc);
        }
    }
}

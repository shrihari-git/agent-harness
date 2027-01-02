using System.Text.Json.Nodes;

namespace AgentHarness;

public static class Tools
{
    public static JsonArray Definitions() => JsonNode.Parse("""
        [
          {
            "type": "function",
            "function": {
              "name": "calculate",
              "description": "Perform a basic arithmetic operation on two numbers.",
              "parameters": {
                "type": "object",
                "properties": {
                  "operation": { "type": "string", "enum": ["add", "subtract", "multiply", "divide"] },
                  "a": { "type": "number" },
                  "b": { "type": "number" }
                },
                "required": ["operation", "a", "b"]
              }
            }
          },
          {
            "type": "function",
            "function": {
              "name": "current_utc_time",
              "description": "Get the current date and time in UTC.",
              "parameters": { "type": "object", "properties": {}, "required": [] }
            }
          }
        ]
        """)!.AsArray();

    public static JsonObject Execute(string name, JsonNode? arguments)
    {
        if (arguments is not JsonObject args)
            return Error("Tool arguments must be an object.");
        if (name == "current_utc_time")
            return new JsonObject { ["time"] = DateTimeOffset.UtcNow.ToString("O") };
        if (name != "calculate")
            return Error("Unknown tool: " + name);
        if (!TryGetNumber(args["a"], out var a) || !TryGetNumber(args["b"], out var b))
            return Error("a and b must be numbers.");
        if (!double.IsFinite(a) || !double.IsFinite(b))
            return Error("a and b must be finite.");
        if (!Agent.TryGetString(args["operation"], out var operation))
            return Error("Unknown operation.");
        if (operation == "divide" && b == 0)
            return Error("Could not calculate the result.");
        double result;
        switch (operation)
        {
            case "add": result = a + b; break;
            case "subtract": result = a - b; break;
            case "multiply": result = a * b; break;
            case "divide": result = a / b; break;
            default: return Error("Unknown operation.");
        }
        return double.IsFinite(result) ? new JsonObject { ["result"] = result } : Error("Result is not finite.");
    }

    private static bool TryGetNumber(JsonNode? node, out double result)
    {
        // Parsing the JSON representation handles both parsed numbers and programmatically created values.
        if (node is JsonValue && double.TryParse(node.ToJsonString(),
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out result))
            return true;
        result = 0;
        return false;
    }

    private static JsonObject Error(string message) => new() { ["error"] = message };
}

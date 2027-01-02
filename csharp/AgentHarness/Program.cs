namespace AgentHarness;

public static class Program
{
    private const string Usage = "Usage: AgentHarness [--model MODEL] [--url URL] [--prompt PROMPT] [--max-tool-rounds NUMBER]";

    public static async Task<int> Main(string[] args)
    {
        string model = "qwen2.5:7b", url = "http://localhost:11434";
        string? prompt = null;
        int maxToolRounds = 5;
        for (int i = 0; i < args.Length; i++)
        {
            var option = args[i];
            if (option is "--help" or "-h")
            {
                Console.WriteLine(Usage);
                return 0;
            }
            if (option is not ("--model" or "--url" or "--prompt" or "--max-tool-rounds") || i + 1 == args.Length)
                return ArgumentError($"Invalid argument: {option}");
            var value = args[++i];
            switch (option)
            {
                case "--model": model = value; break;
                case "--url": url = value; break;
                case "--prompt": prompt = value; break;
                case "--max-tool-rounds":
                    if (!int.TryParse(value, out maxToolRounds) || maxToolRounds < 0)
                        return ArgumentError("--max-tool-rounds must be non-negative");
                    break;
            }
        }
        if (!Uri.TryCreate(url, UriKind.Absolute, out var server) ||
            (server.Scheme != Uri.UriSchemeHttp && server.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(server.Host) || !string.IsNullOrEmpty(server.Query) ||
            !string.IsNullOrEmpty(server.Fragment))
            return ArgumentError("--url must be a valid HTTP(S) server URL without a query or fragment");

        using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        var agent = new Agent(new OllamaClient(httpClient, server, model));
        if (prompt is not null)
        {
            try { Console.WriteLine(await agent.RunTurnAsync(prompt, maxToolRounds)); }
            catch (AgentException exc)
            {
                Console.Error.WriteLine($"Error: {exc.Message}");
                return 1;
            }
            return 0;
        }

        Console.WriteLine("Agent ready. Type 'exit' or press Ctrl-D to quit.");
        while (true)
        {
            Console.Write("You: ");
            var line = Console.ReadLine();
            if (line is null) { Console.WriteLine(); return 0; }
            line = line.Trim();
            if (line.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
                line.Equals("quit", StringComparison.OrdinalIgnoreCase))
                return 0;
            if (line.Length == 0)
                continue;
            try { Console.WriteLine($"Agent: {await agent.RunTurnAsync(line, maxToolRounds)}"); }
            catch (AgentException exc) { Console.Error.WriteLine($"Error: {exc.Message}"); }
        }
    }

    private static int ArgumentError(string message)
    {
        Console.Error.WriteLine($"Error: {message}\n{Usage}");
        return 2;
    }
}

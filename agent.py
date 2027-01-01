#!/usr/bin/env python3
"""A small, local Ollama agent with bounded tool use."""

import argparse
from datetime import datetime, timezone
import json
import math
import sys
from urllib.error import HTTPError, URLError
from urllib.parse import urlsplit
from urllib.request import Request, urlopen


TOOLS = [
    {
        "type": "function",
        "function": {
            "name": "calculate",
            "description": "Perform a basic arithmetic operation on two numbers.",
            "parameters": {
                "type": "object",
                "properties": {
                    "operation": {
                        "type": "string",
                        "enum": ["add", "subtract", "multiply", "divide"],
                    },
                    "a": {"type": "number"},
                    "b": {"type": "number"},
                },
                "required": ["operation", "a", "b"],
            },
        },
    },
    {
        "type": "function",
        "function": {
            "name": "current_utc_time",
            "description": "Get the current date and time in UTC.",
            "parameters": {"type": "object", "properties": {}, "required": []},
        },
    },
]


class AgentError(Exception):
    """An error that can be shown to the user."""


def execute_tool(name, arguments):
    if not isinstance(arguments, dict):
        return {"error": "Tool arguments must be an object."}
    if name == "current_utc_time":
        return {"time": datetime.now(timezone.utc).isoformat()}
    if name != "calculate":
        return {"error": "Unknown tool: " + str(name)}

    a, b = arguments.get("a"), arguments.get("b")
    if any(isinstance(n, bool) or not isinstance(n, (int, float)) for n in (a, b)):
        return {"error": "a and b must be numbers."}
    try:
        if not math.isfinite(a) or not math.isfinite(b):
            return {"error": "a and b must be finite."}
        operation = arguments.get("operation")
        if operation == "add":
            result = a + b
        elif operation == "subtract":
            result = a - b
        elif operation == "multiply":
            result = a * b
        elif operation == "divide":
            result = a / b
        else:
            return {"error": "Unknown operation."}
        if not math.isfinite(result):
            return {"error": "Result is not finite."}
    except (OverflowError, ZeroDivisionError):
        return {"error": "Could not calculate the result."}
    return {"result": result}


class Ollama:
    def __init__(self, url, model):
        self.url = url.rstrip("/") + "/api/chat"
        self.model = model

    def chat(self, messages):
        body = json.dumps({
            "model": self.model,
            "messages": messages,
            "tools": TOOLS,
            "stream": False,
        }).encode("utf-8")
        request = Request(self.url, data=body, headers={"Content-Type": "application/json"})
        try:
            with urlopen(request, timeout=120) as response:
                data = json.load(response)
        except HTTPError as exc:
            raise AgentError(f"Ollama returned HTTP {exc.code}. Check the model and server.") from exc
        except (URLError, TimeoutError, OSError) as exc:
            raise AgentError(f"Could not reach Ollama: {exc}") from exc
        except (ValueError, UnicodeError) as exc:
            raise AgentError("Ollama returned invalid JSON.") from exc
        if not isinstance(data, dict) or not isinstance(data.get("message"), dict):
            raise AgentError("Ollama returned an invalid chat response.")
        return data["message"]


def run_turn(client, messages, prompt, max_tool_rounds=5):
    # Work on a copy so a failed turn does not corrupt conversation history.
    turn = messages + [{"role": "user", "content": prompt}]
    for round_number in range(max_tool_rounds + 1):
        message = client.chat(turn)
        calls = message.get("tool_calls", [])
        if not isinstance(calls, list):
            raise AgentError("Ollama returned invalid tool calls.")
        turn.append(message)
        if not calls:
            content = message.get("content")
            if not isinstance(content, str):
                raise AgentError("Ollama returned an invalid assistant message.")
            messages[:] = turn
            return content
        if round_number == max_tool_rounds:
            raise AgentError("Maximum tool rounds exceeded.")
        for call in calls:
            function = call.get("function") if isinstance(call, dict) else None
            if not isinstance(function, dict) or not isinstance(function.get("name"), str):
                raise AgentError("Ollama returned an invalid tool call.")
            arguments = function.get("arguments", {})
            if isinstance(arguments, str):
                try:
                    arguments = json.loads(arguments)
                except ValueError:
                    arguments = None
            result = execute_tool(function["name"], arguments)
            turn.append({
                "role": "tool",
                "tool_name": function["name"],
                "content": json.dumps(result),
            })
    raise AgentError("Maximum tool rounds exceeded.")


def main(argv=None):
    parser = argparse.ArgumentParser(description="Chat with a local Ollama agent.")
    parser.add_argument("--model", default="qwen2.5:7b", help="Ollama model name")
    parser.add_argument("--url", default="http://localhost:11434", help="Ollama server URL")
    parser.add_argument("--prompt", help="Run one prompt instead of an interactive session")
    parser.add_argument("--max-tool-rounds", type=int, default=5)
    args = parser.parse_args(argv)
    if args.max_tool_rounds < 0:
        parser.error("--max-tool-rounds must be non-negative")
    try:
        server = urlsplit(args.url)
        if server.scheme not in ("http", "https") or not server.hostname:
            raise ValueError
        server.port
    except ValueError:
        parser.error("--url must be a valid HTTP(S) server URL")

    client = Ollama(args.url, args.model)
    messages = []
    if args.prompt is not None:
        try:
            print(run_turn(client, messages, args.prompt, args.max_tool_rounds))
        except AgentError as exc:
            print(f"Error: {exc}", file=sys.stderr)
            return 1
        return 0

    print("Agent ready. Type 'exit' or press Ctrl-D to quit.")
    while True:
        try:
            prompt = input("You: ").strip()
        except (EOFError, KeyboardInterrupt):
            print()
            return 0
        if prompt.lower() in ("exit", "quit"):
            return 0
        if not prompt:
            continue
        try:
            print("Agent:", run_turn(client, messages, prompt, args.max_tool_rounds))
        except AgentError as exc:
            print(f"Error: {exc}", file=sys.stderr)


if __name__ == "__main__":
    sys.exit(main())

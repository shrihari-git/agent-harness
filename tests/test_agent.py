import io
import json
import unittest
from unittest.mock import patch
from urllib.error import URLError

from agent import AgentError, Ollama, execute_tool, main, run_turn


class FakeClient:
    def __init__(self, responses):
        self.responses = iter(responses)
        self.requests = []

    def chat(self, messages):
        self.requests.append(list(messages))
        return next(self.responses)


class AgentTests(unittest.TestCase):
    def test_tool_round_and_history(self):
        client = FakeClient([
            {"role": "assistant", "tool_calls": [
                {"function": {"name": "calculate", "arguments": {
                    "operation": "multiply", "a": 23, "b": 17,
                }}},
            ]},
            {"role": "assistant", "content": "391"},
            {"role": "assistant", "content": "Hello again"},
        ])
        messages = []
        self.assertEqual(run_turn(client, messages, "Calculate"), "391")
        self.assertEqual(json.loads(client.requests[1][-1]["content"]), {"result": 391})
        self.assertEqual(run_turn(client, messages, "Hi again"), "Hello again")
        self.assertEqual(client.requests[2][0]["content"], "Calculate")

    def test_limit_does_not_save_partial_turn(self):
        client = FakeClient([{"role": "assistant", "tool_calls": [
            {"function": {"name": "current_utc_time", "arguments": {}}},
        ]}] * 2)
        messages = [{"role": "user", "content": "Earlier"}]
        with self.assertRaisesRegex(AgentError, "Maximum tool rounds"):
            run_turn(client, messages, "Now?", 1)
        self.assertEqual(messages, [{"role": "user", "content": "Earlier"}])

    def test_tool_errors(self):
        self.assertIn("error", execute_tool("calculate", {"a": 1, "b": 0, "operation": "divide"}))
        self.assertIn("error", execute_tool("calculate", {"a": True, "b": 1, "operation": "add"}))
        self.assertIn("error", execute_tool("other", {}))
        self.assertIn("time", execute_tool("current_utc_time", {}))

    def test_bad_tool_arguments_are_returned_to_model(self):
        client = FakeClient([
            {"role": "assistant", "tool_calls": [
                {"function": {"name": "calculate", "arguments": "not json"}},
            ]},
            {"role": "assistant", "content": "Sorry"},
        ])
        run_turn(client, [], "Calculate")
        self.assertIn("error", json.loads(client.requests[1][-1]["content"]))

    def test_ollama_request(self):
        response = io.BytesIO(b'{"message":{"role":"assistant","content":"Hello"}}')
        with patch("agent.urlopen", return_value=response) as urlopen:
            message = Ollama("http://localhost:11434/", "model").chat([])
        request = urlopen.call_args.args[0]
        self.assertEqual(request.full_url, "http://localhost:11434/api/chat")
        self.assertEqual(json.loads(request.data)["model"], "model")
        self.assertFalse(json.loads(request.data)["stream"])
        self.assertEqual(message["content"], "Hello")

    def test_connection_error_is_reported(self):
        with patch("agent.urlopen", side_effect=URLError("unavailable")):
            with patch("sys.stderr", new_callable=io.StringIO) as stderr:
                self.assertEqual(main(["--prompt", "Hello"]), 1)
        self.assertIn("Could not reach Ollama", stderr.getvalue())

    def test_invalid_server_url_is_rejected(self):
        with patch("sys.stderr", new_callable=io.StringIO):
            with self.assertRaises(SystemExit) as exc:
                main(["--url", "not-a-url", "--prompt", "Hello"])
        self.assertEqual(exc.exception.code, 2)


if __name__ == "__main__":
    unittest.main()

# Agent harness

A small, dependency-free Python agent that runs open-source models locally
through [Ollama](https://ollama.com/). It keeps conversation history and lets
the model use a calculator and a UTC clock.

## Get started

Install and start Ollama, then pull a model that supports tool calling:

```sh
ollama pull qwen2.5:7b
python3 agent.py
```

Requires Python 3.9 or newer. Enter messages at the prompt; use `exit` or
Ctrl-D to quit. For a single response:

```sh
python3 agent.py --model qwen2.5:7b --prompt "What is 23 times 17?"
```

Use `--url` to select an Ollama server (default `http://localhost:11434`) and
`--max-tool-rounds` to limit consecutive tool calls (default 5). Only connect
to servers you trust: prompts and tool results are sent to that server.
The model must support Ollama's tool-calling API.

Run the tests with `python3 -m unittest discover -s tests`.

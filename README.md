# DevOpsAgent.Demo

A minimal C# demo that uses the **OpenAI Responses API** with **function/tool calling** to perform a very small, tightly-scoped set of Docker operations.

The goal is to show a safe, understandable pattern for an AI-driven DevOps helper:

- create a tiny demo app in a workspace
- build a Docker image from that workspace
- run a container from the image
- verify the app is reachable
- inspect running containers and logs

This demo is intentionally conservative. It does **not** expose arbitrary shell execution. Instead, it exposes a few narrow tools, and each one is wrapped in guardrails.

## Configuration

The OpenAI API key can be configured in either place:

- `Agent:OpenAiApiKey` in `src/DevOpsAgent.Demo/appsettings.json`
- `OPENAI_API_KEY` environment variable

If both are set, the value from `appsettings.json` is used.

## Testing Prompts

Use these short prompts in the console app to verify the demo:

```text
Create a minimal nginx container demo in the workspace, build it, run it on port 8088, verify it works, and show me the logs.
```

```text
List the demo containers.
```

```text
List the demo images.
```

```text
Inspect the running demo container.
```

```text
Show the last 50 log lines from the demo container.
```

```text
Run ls inside the demo container.
```

```text
Stop the demo container.
```

```text
Remove the demo container.
```

```text
Start the demo container and wait for the service status up to 3 times.
```

```text
Remove the demo image and rebuild it from the workspace.
```

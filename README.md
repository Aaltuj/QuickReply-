# WriteMessageLLM

A PowerToys Command Palette extension that writes email replies with the Ollama
Cloud API. The LLM transport and task prompt are separated so more LLM-powered
commands can be added without duplicating API code.

## Configure

Create an Ollama API key at `ollama.com`, then set it as a **user** environment
variable:

```powershell
.\Configure-Ollama.ps1
```

The interactive script hides the API key while you type it and prompts for the
model and API URL. Alternatively, configure the variables manually:

```powershell
[Environment]::SetEnvironmentVariable(
    "OLLAMA_API_KEY",
    "your-key",
    [EnvironmentVariableTarget]::User)
```

Optional settings:

```powershell
[Environment]::SetEnvironmentVariable("OLLAMA_MODEL", "gpt-oss:20b", "User")
[Environment]::SetEnvironmentVariable("OLLAMA_BASE_URL", "https://ollama.com/api/", "User")
```

Restart PowerToys (or sign out and back in) after changing environment
variables so the extension process receives them.

## Error logs

The extension writes daily logs to its packaged local data folder:

```text
%LOCALAPPDATA%\Packages\<WriteMessageLLM package>\LocalState\Logs
```

The exact folder is shown in the form when a request fails. Logs include
timestamps, endpoint, model, HTTP status, duration, and exception information.
They never include the API key, received email, instructions, prompt, or
generated reply. Logs older than seven days are removed automatically.

## Security boundaries

- Remote Ollama endpoints must use HTTPS. Plain HTTP is accepted only for a
  loopback development server.
- Redirects are disabled so the bearer token cannot be forwarded to another
  host.
- Email, instruction, follow-up, response-size, output-token, timeout, and
  conversation-turn limits are enforced.
- Provider error bodies are not displayed or logged because they may echo
  submitted content.
- Email content is explicitly treated as untrusted data in the system prompt.
- Generated replies are escaped before Markdown rendering in the details pane.
- Only one model request can run at a time.

The API key is stored as a user-scoped environment variable. This keeps it out
of the repository and package, but other processes running as the same Windows
user may be able to read it. Use a dedicated, revocable Ollama key and rotate it
if the workstation is compromised.

For a local Ollama server, set `OLLAMA_BASE_URL` to
`http://localhost:11434/api/`. A key is not required for the local API.

## Build and deploy

1. Open `WriteMessageLLM.sln` in Visual Studio.
2. Select `x64` or `ARM64`.
3. Use **Build > Deploy WriteMessageLLM**.
4. In Command Palette, run **Reload Command Palette Extension**.
5. Open **Write an email reply**.

Building alone does not register the MSIX package; use **Deploy**.

## Add another LLM task

1. Add an input record and an `ILlmTask<TInput>` implementation under `Tasks`.
2. Build a form/page for that task.
3. Reuse `OllamaClient` to execute the task's `LlmRequest`.
4. Add the page to `WriteMessageLLMCommandsProvider.TopLevelCommands()`.

Secrets stay outside the repository. Do not add API keys to source files,
manifests, or Adaptive Card data.

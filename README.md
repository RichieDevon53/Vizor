# Vizor

Ask AI anything from anywhere in Windows, including about what is on your screen. The answer prints in a small cockpit-style panel in the corner, out of the way of your work.

A native tray app (.NET Framework WinForms): one exe, no dependencies.

## Usage

| Shortcut | What it does |
|---|---|
| `Ctrl+Alt+Space` | Ask anything |
| `Ctrl+Alt+M` | Attach your screen, then type a question about it |
| `Enter` | Send |
| `Esc` in the palette | Close the palette and the answer |

- A screenshot is only sent when you press Enter. **Remove screen** discards it.
- Ask where something is and Vizor locks a target frame onto it on your screen. The frame lets clicks through and disappears when you scroll, switch windows, or press `Esc`. If Vizor is not sure, it answers in text only.
- Answers fade out on their own after a while. Hover over one to keep it.
- **Follow up** continues the conversation, with the same screen if the question was about one.
- Click an item under Recent to reopen its answer.
- Simple time, date, arithmetic, and unit questions are answered instantly without AI.

## Widget

A small panel that stays on the desktop. Drag its header to move it, click the header to fold it. It only takes the keyboard when you click Reply.

- **Sessions:** what each [Hermes](https://hermes-agent.nousresearch.com) session is doing, with cards to answer approvals and questions. It shows how long the turn has run and, when the agent keeps a to-do list, the current step and how many are done. Hover over a session to see the next step. Without a list there is no percentage, because Vizor does not guess one. Click a session to reply to it or stop its turn; a reply sent while it works runs after that turn. When an agent has produced nothing for 5 minutes, or 12 during a long command, a card tells you it may be stuck.
- **Time left:** once Vizor has seen enough turns on this computer, it shows a limit such as "likely under 10m more". Three out of four comparable turns finished within it. Only lengths are stored, in `%APPDATA%\vizor\pace.json`.
- **Today:** what you worked on today, newest first.
- **MoM:** short minutes of each finished meeting, also written to a Markdown file. Private meetings stay covered until you click them, and go to a separate file. Tasks assigned to you stay on top until you tick them, also on later days. List the names you go by in `deck.json`: `"me": ["Fern"]`.
- **Jobs:** the recorder, its queue, scheduled Hermes jobs, background processes. A red dot on the tab means something failed.
- **Usage:** what the LiteLLM key has spent, and how much of each subscription is used. If a limit will run out before it resets at the present pace, it says when. List the accounts under `quota` in `deck.json`, as a name and a Hermes provider, or `agy` for Gemini through the Antigravity CLI: `"quota": {"OpenCode Go": "opencode-go", "Gemini": "agy"}`. Vizor asks those tools for their usage report and never reads a login token.

Today, MoM, and the recorder controls need Iris, a separate local recorder. Point to it in `%APPDATA%\vizor\deck.json` with `iris` (its folder) `python` (its `pythonw.exe`), and `data` if the recordings live in another folder. Vizor never starts a recording by itself: only **Start Iris** does, and recording ends when Vizor quits.

The widget is left out of screen sharing and screenshots. Change that in the tray menu.

## Getting started

Requires Windows 10 or 11 with .NET Framework 4.x.

```bat
scripts\build.bat
start.vbs
```

Then connect a model in Settings:

- **OpenCode Go** (default): sign in with `opencode auth login`, or paste an API key in Settings. Settings shows how much of the plan is used.
- **Gemini**: paste a key from Google AI Studio. It has a free daily quota, but Google may read and use what you send on it, so keep private and work screens away.
- **OpenRouter**: paste a key. Models ending in `:free` cost nothing and have a small daily quota.
- **OpenCode Zen**: paid per request. Its free models are left out because they are reserved for the OpenCode client.
- **Custom**: any OpenAI-compatible server, such as Ollama. Type the address and model names; the key is optional.

**Test** checks the settings on screen before you save them. Each provider remembers its own key and models. When a provider fails or runs out of quota, Vizor offers **Use OpenCode Go** for that question and never switches by itself.

Your OpenCode sign-in is only used for `opencode.ai` and is never sent to another server.

## Settings

Shortcuts, provider, answer and screen models, how long answers stay, position (bottom right or left), text size, theme (Oblivion, Elite, or NASA), animation, start at login, and language. Vizor is in English by default; Bahasa Indonesia is available. Answers follow the language of your question.

**Mark it on screen when I ask where** sends the screenshot in one extra request to the screen model, next to the answer. Turn it off to save usage. Small, closely packed things, such as organs in a diagram, are often left unmarked. It currently works with Muse Ember 1.1 only, the one model whose accuracy has been measured.

**Zoom in on the part you ask about** uses [Jev](https://docs.typesafe.ai/) to find the relevant area and sends a close-up, so small text is easier to read. It works with OpenCode only, on screens wider than 1280 px. Jev's image support is experimental; if it fails, Vizor uses the plain screenshot.

## Privacy

- Questions and screenshots you send go to the model provider you chose, under that provider's data policy.
- Text history is stored locally in `%APPDATA%\vizor`. Screenshots are kept in memory only.
- The widget keeps your open meeting tasks, including those from private meetings, as plain text in `%APPDATA%\vizor\tasks.json`.
- Replies you type in the widget go to your local Hermes, which sends them to the model that session uses.
- An API key entered in Settings is encrypted for your Windows account in `%APPDATA%\vizor\config.json`.

## Development

```bat
Vizor.exe --selftest > result.txt
Vizor.exe --demo answer --shot C:\path\answer.png
Vizor.exe --deck C:\path\widget.png oblivion
```

Demo states: `home`, `screen`, `settings`, `lens`, `answer`, `answerlong`, `answererror`, `answerfade`, `point`, and `live` (sends a real request; use `--ask` and `--image`). Add `--lang id` for Indonesian, or `--theme elite` for another palette.

Interface text is written in English in the code; translations live in `src/Lang.cs`. Visual rules are in [DESIGN.md](DESIGN.md). Icons are generated with `uv run --no-project --with pillow python scripts/generate_icon.py`.

Vizor is a personal project and is not affiliated with OpenCode or TypeSafe AI.

The look is based on chuanqisun's [Helios study](https://code.chuanqisun.com/continuous-ui/). Space Grotesk and IBM Plex Mono are bundled under the SIL Open Font License; see `assets/fonts`.

# Inky

Ask AI anything from anywhere in Windows, including about what is on your screen. The answer is written in ink on white brush strokes in the corner, out of the way of your work.

A native tray app (.NET Framework WinForms): one exe, no dependencies.

## Usage

| Shortcut | What it does |
|---|---|
| `Ctrl+Alt+Space` | Ask anything |
| `Ctrl+Alt+M` | Attach your screen, then type a question about it |
| `Enter` | Send |
| `Esc` in the palette | Close the palette and the answer |

- A screenshot is only sent when you press Enter. **Remove screen** discards it.
- Ask where something is and Inky circles it on your screen. The circle lets clicks through and disappears when you scroll, switch windows, or press `Esc`. If Inky is not sure, it answers in text only.
- Answers fade out on their own after a while. Hover over one to keep it.
- **Follow up** continues the conversation, with the same screen if the question was about one.
- Click an item under Recent to reopen its answer.
- Simple time, date, arithmetic, and unit questions are answered instantly without AI.

## Getting started

Requires Windows 10 or 11 with .NET Framework 4.x.

```bat
scripts\build.bat
start.vbs
```

Then connect a model, either way:

- **OpenCode Go** (default): sign in with `opencode auth login`, or add an API key in Settings.
- **Another OpenAI-compatible server**: set the API address, API key, and models in Settings. A local server can go without a key. This path has not been tested with every provider.

Your OpenCode sign-in is only used for `opencode.ai` and is never sent to another server.

## Settings

Shortcuts, answer and screen models, how long answers stay, position (bottom right or left), text size, animation, API address, start at login, and language. Inky is in English by default; Bahasa Indonesia is available. Answers follow the language of your question.

**Circle it on screen when I ask where** sends the screenshot in one extra request to the screen model, next to the answer. Turn it off to save usage. Small, closely packed things, such as organs in a diagram, are often left uncircled.

**Zoom in on the part you ask about** uses [Jev](https://docs.typesafe.ai/) to find the relevant area and sends a close-up, so small text is easier to read. It works with OpenCode only, on screens wider than 1280 px. Jev's image support is experimental; if it fails, Inky uses the plain screenshot.

## Privacy

- Questions and screenshots you send go to the model provider you chose, under that provider's data policy.
- Text history is stored locally in `%APPDATA%\inky`. Screenshots are kept in memory only.
- An API key entered in Settings is stored as plain text in `%APPDATA%\inky\config.json`.

## Development

```bat
Inky.exe --selftest > result.txt
Inky.exe --demo ink --shot C:\path\ink.png
```

Demo states: `home`, `screen`, `settings`, `ink`, `inklong`, `inkerror`, `inkfade`, `point`, and `live` (sends a real request; use `--ask` and `--image`). Add `--lang id` for Indonesian.

Interface text is written in English in the code; translations live in `src/Lang.cs`. Visual rules are in [DESIGN.md](DESIGN.md). Icons are generated with `uv run --no-project --with pillow python scripts/generate_icon.py`.

Inky is a personal project and is not affiliated with OpenCode or TypeSafe AI.

# Vizor

Ask AI anything from anywhere in Windows, including about what is on your screen. The answer prints in a small cockpit-style panel in the corner, out of the way of your work.

A native tray app (.NET Framework WinForms): one exe, no dependencies.

## Usage

| Shortcut | What it does |
|---|---|
| `Ctrl+Alt+Space` | Ask anything |
| `Ctrl+Alt+M` | Attach your screen, then type a question about it |
| `Ctrl+Alt+H` | Ask [Hermes](https://hermes-agent.nousresearch.com) once: one question, one answer |
| `Enter` | Send |
| `Esc` in the palette | Close the palette and the answer |

- A screenshot is only sent when you press Enter. **Remove screen** discards it.
- Ask where something is and Vizor locks a target frame onto it on your screen. The frame lets clicks through and disappears when you scroll, switch windows, or press `Esc`. If Vizor is not sure, it answers in text only.
- **Ask Hermes once** uses your Hermes model and can search the web, but cannot change files or run commands. Its session never shows up in the session lists and is deleted after the answer. The answer is not saved either, so it stays on screen until you close it.
- Answers fade out on their own after a while. Hover over one to keep it.
- **Follow up** continues the conversation, with the same screen if the question was about one.
- Click an item under Recent to reopen its answer.
- Ask **"when did I last discuss X?"** or **"kapan gw bahas X?"** to search your Iris notes. The search runs on your computer and nothing is sent to a model. Private meetings are left out.
- Simple time, date, arithmetic, and unit questions are answered instantly without AI.

## Widget

A small panel that stays on the desktop. Drag its header to move it, click the header to fold it. It only takes the keyboard when you click Reply or New task. Click NEEDS YOU in the header to go to the question; with more than one, or with failed turns, you get a list. A session that changes the same file as another one says which file.

- **Sessions:** what each [Hermes](https://hermes-agent.nousresearch.com) session is doing, with cards to answer approvals and questions. It shows how long the turn has run and, when the agent keeps a to-do list, the current step and how many are done. Hover over a session to see the next step. Without a list there is no percentage, because Vizor does not guess one. Click a session to reply to it or stop its turn; a reply sent while it works runs after that turn. When an agent has produced nothing for 5 minutes, or 12 during a long command, a card tells you it may be stuck.
- **Where a session runs:** each row shows where it was opened (`PC`, `WA` for WhatsApp, or the name Hermes gives it) and the folder it started in. Hover for the full path. When two busy sessions share a folder or Git repository, both rows say so in red. Your home folder, drive roots, and temporary folders never count.
- **What a turn did:** the card of a finished turn lists the files edited, the test result, and the steps still open. These come from the tool results, not from the reply. Files changed by shell commands or subagents are not seen. If the output does not show a result, the card says "result unclear".
- **New task:** type a task, choose a folder, and run it in a new session, or add it to the queue. The queue runs one task at a time, up to 10. It pauses when a task fails, is stopped, or ends without a clear result, when a subscription is at 90%, and after Vizor restarts. If a quota report is unavailable, the queue goes on without that check.
- **Pet:** Inky Visor, an armoured octopus, lives in a wide voxel sea seen from above: his station in the middle, and around it the bones of a leviathan, a broken ship, ruins, hot springs, crystals and a kelp forest. With nothing to do he swims out to look at them, and work calls him back. Eight lamps are lit for the sessions at work, and the light follows the clock. He walks to the console for typing and writing, to the dome for reading and searching, to the landing pad to hand work to subagents, and stays in the middle otherwise. Each busy arm is one session and moves like its tool. He is happy after passing tests, squirts ink when a turn fails, waves while a session waits for you, and sleeps after ten quiet minutes. He grows with finished turns and can lose nothing. Left drag moves, right drag turns, Q and E turn, the wheel has four zoom steps, the first shows the whole sea, and double click or CENTRE returns. Click an arm to see its session, or stroke his head. He earns armour pieces and wears one per place. Up to three times a day he brings three headlines, two about AI and one about anything else, and holds a paper until you have read them. NEWS on his page asks for more. Titles, sources and links are shown as published. The same Inky Visor sits on the widget: a click opens his page, and Settings can hide him. Every subagent is a young octopus that goes to where its tool is used; click one to choose its session. A session that ends after nobody touched the computer for five minutes leaves a bottle with its last reply; the letters are gone when Vizor closes. When a test fails, its name appears above him in ink for some seconds.
- **Focus:** press FOCUS for 25, 50, or 90 minutes without interruptions. Cards and sounds wait, except approvals; questions from an agent wait too. At the end you get what was held and what finished meanwhile, and a button for a short break in the Lounge.
- **During calls:** while a meeting app or browser uses the microphone, sounds and cards wait, except approvals. They appear together when the call ends. Turn this off in the tray menu.
- **Where you left off:** after 30 minutes away, one card lists what finished, what waits for you, and the last work Iris saw.
- **Voice:** click VOICE in the reply box, or press `Ctrl+M`, speak, and stop. The words land in the box so you can check them; nothing is sent by itself. It uses the speech command from your Hermes settings (`stt` in `config.yaml`).
- **Lounge:** a separate window for breaks. Open it with LOUNGE at the bottom of the widget or from the tray menu. Resize it, snap it, or double-click its title bar to fill the screen; it remembers its size.
  - **Orbit:** your sessions as planets, subagents as ships that fly to the tools they use, and every other tool call as a shot of light. Click a planet to dive into its city: buildings are changed files, grouped by folder, with one floor per edit. Click one to read its changes, or a test tower to see which tests failed. The road is the to-do list, landing pads are subagents. REPLAY THIS TURN builds the city again from the start. You can answer an approval there. Left and Right fly to the next planet, Escape goes back. Click the core in the middle to enter the bridge: all sessions on one table, waiting approvals one after another, what is left of each plan, the task queue, and the network. REPLAY plays a recorded day in 60 seconds: Space plays and pauses, Left and Right jump. All of it comes from real events.
  - **Music:** the song playing on your PC, its cover and buttons, and two views drawn from the real sound.
  - **TV:** [ytch.tv](https://ytch.tv) as it is, or MY CHANNELS: copy a YouTube livestream, channel, video, or playlist link and press ADD LINK. When a saved livestream ends, Vizor looks for that channel's next one. MINI moves the picture to a small window in the corner, where it keeps playing while you work.
  - **Games:** Blocks, Chess, Mines, and 2048 on one page. Click one to play it there, or ENLARGE it. AI PLAYS ALL lets local solvers play all four on boards of their own, at a human pace, game after game; your games stay as you left them.
  - **Draw:** a canvas without edges. Shapes, arrows that hold on to them, notes, text, pasted pictures; a rough circle, box or line is made clean. DIAGRAM turns words into boxes and arrows, INKY draws what you ask, DUET goes on with your drawing, ASK answers a question about what you selected or circled, MAP draws the parts of a project from its own files, BOARDS also finds words on all boards (Ctrl+F) and shows earlier versions, one for every five minutes of drawing, kept for 30 days. MORE has a part of the screen (S), a spoken note (M), a laser that fades (K) and a show (F5) that goes from frame to frame or along the arrows, TASK gives the drawing to Hermes, RUN puts the boxes into the queue in the order of the arrows. Boards are saved in `%APPDATA%\vizor\drawings` as Excalidraw files. A drawing goes to the model only when you press INKY, DUET, ASK or DIAGRAM with plain words; MAP stays on your computer.
  - **Trophies:** a wall of walnut cabinets with 3D trophies. Your own honors come from `%APPDATA%\vizor\trophies.json`, which Vizor only reads; the others are earned by using Vizor. Click takes one out, drag turns it. It needs Microsoft's WebView2 runtime; without it the page is a plain list. It works offline.
  - **Blocks, Mines, and 2048:** play yourself, or watch a local solver that sees only what you see.
  - **Chess:** play [Stockfish](https://stockfishchess.org). Your move comes first; then you see what the engine would have played. Positions you got wrong come back as exercises after 1, 3, 7, 16, and 35 days: press TRAIN or T.
- **Time left:** once Vizor has seen enough turns on this computer, it shows a limit such as "likely under 10m more". Three out of four comparable turns finished within it. Only lengths are stored, in `%APPDATA%\vizor\pace.json`.
- **Today:** what you worked on today, newest first.
- **MoM:** short minutes of each finished meeting, also written to a Markdown file. Private meetings stay covered until you click them, and go to a separate file. Tasks assigned to you stay on top until you tick them, also on later days. List the names you go by in `deck.json`: `"me": ["Fern"]`.
- **Jobs:** the network, the recorder, its queue, scheduled Hermes jobs, background processes. A red dot on the tab means something failed. The network is checked every 20 seconds, step by step: router, internet, DNS, AI server. You can see where a connection breaks, and the last three outages. One lost ping raises no alarm.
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
- Questions asked with **Ask Hermes once** go to your local Hermes, which sends them to its default model. If Vizor quits before the session is deleted, it deletes it at the next start.
- Replies and tasks you type in the widget go to your local Hermes, which sends them to the model that session uses.
- Voice recordings go to the speech service set up in Hermes. Vizor deletes the recording right afterwards.
- Vizor records what your agents did for 14 days in `%APPDATA%\vizor\diary`: times, event types, tool stations, results, and session titles. Commands, arguments, and replies are never stored.
- Inky keeps only counts and dates, in `%APPDATA%\vizor\inky.json`. Letters and the names of failed tests are only in memory.
- News is read straight from Hacker News, OpenAI, Google DeepMind, Hugging Face, arXiv, The Verge and Google. Nothing about you is sent, and no model is asked. `news.json` keeps which links were shown. Settings can switch it off.
- What changed in a file is kept in memory for the current turn only, never on disk. The text of files with keys, such as `.env`, is not kept at all.
- Music never saves or sends sound or titles.
- TV opens ytch.tv, which plays videos from YouTube. MY CHANNELS uses YouTube's own player and reads YouTube's public pages to find a livestream. Both sites see your visit like any browser. Your channels are kept in `%APPDATA%\vizor\lounge.json`. It runs in Microsoft WebView2 with its own profile in `%APPDATA%\vizor\webview2`.
- Stockfish (GPL-3) is not part of Vizor. It is downloaded from its official GitHub page only when you click the button.
- Queued tasks are kept as plain text in `%APPDATA%\vizor\queue.json` until they start.
- The network check contacts your router, `1.1.1.1` (and `8.8.8.8` if that fails), your DNS server, and `api.anthropic.com`. It sends no key and none of your data.
- Older Iris days have no private mark. For those, the notes search leaves out minutes that mention things like salaries, job interviews, or performance reviews, which can miss some.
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

The look is based on chuanqisun's [Helios study](https://code.chuanqisun.com/continuous-ui/). Space Grotesk and IBM Plex Mono are bundled under the SIL Open Font License; see `assets/fonts`. The small character animations are cut from ascii-magic-art (MIT, see `assets/ascii`). Inky Visor's tank is baked by `scripts/make_tank.py` into `assets/tank/tank.bin`.

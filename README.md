<p align="center"><img src="assets/icon.png" width="128" alt="Wingmate logo"></p>
<h1 align="center">Wingmate</h1>
<p align="center"><b>A voice companion that sees and operates your computer.</b><br>
Talk casually, in Indonesian or English. The AI you choose does the work. Free and open source.<br>
<i><a href="README.id.md">Bahasa Indonesia</a></i></p>

<p align="center"><img src="assets/panels.png" width="820" alt="The Wingmate window: conversation with the day and night slider, routines, the small pill, and Setup"></p>

- **A real conversation.** The microphone stays open, answers are read aloud, and you can cut in at any time, even while it works.
- **At home in Indonesian.** Everyday language is welcome, and a natural Indonesian voice is one click away.
- **Routines.** Show it once, then repeat it with one click and no AI.
- **Away mode.** The screen goes black, the AI keeps working, and the Mac locks when someone touches it, or after 30 minutes without work. Setup lets you choose up to 12 hours.
- **Off until you press Start**, and everything an AI does is listed under **Activity**.
- **Your choice of AI.** Wingmate finds what is on your computer: Claude Code, Codex, Qwen Code, Gemini CLI, or a local model. Anything else that speaks MCP can connect too.

> **Status: 0.7.0, experimental.** Keep an eye on the screen, and do not start with important accounts or data.

| System | State |
|---|---|
| macOS 14+ | Main version, tested most. This page is about it |
| [Linux](linux/README.md) | Tested automatically on a virtual desktop only. Needs X11 for everything |
| [Windows](windows/README.md) | Reading, clicking and typing are tested automatically on real Windows. Nobody has used it day to day yet |

The window is the same everywhere: choosing an AI, Chat, Routines, Activity, Setup, and day or night. Away mode and cutting in by voice are only on the Mac so far.

## Install on a Mac

You need macOS 14 or later, the Xcode Command Line Tools, and one AI: Claude Code or Codex (signed in), Qwen Code, Gemini CLI, another AI app that speaks MCP, or a local model.

```sh
git clone https://github.com/thehushednest/wingmate
cd wingmate
./install.sh
```

**Setup** in the small window then walks you through the permission, your AI and its model, your language and the voice. The app is not signed with a developer certificate, so macOS may ask for the permissions again after an update.

**Get it only from [github.com/thehushednest/wingmate](https://github.com/thehushednest/wingmate).** Wingmate can operate your computer, so a changed copy from elsewhere could do harm. It opens no network port, sends no usage data, and does not update itself.

## Use it

1. Press **Start**. Until then, no AI can see or do anything through Wingmate.
2. Turn the **microphone** on and talk. Green means your turn, orange means it is speaking, grey means it is working.
3. Cut in whenever you like: "no, the other one", or just "stop".
4. Or type at the bottom of **Chat**.
5. Say "save that as a routine" to keep what it just did.

**–** makes the window a small pill; click the wing to open it again. **×** stops Wingmate and closes the window; the wing in the menu bar brings it back.

**Stop**, or Esc twice, switches everything off. **Control+Option+Space** asks one thing without a conversation. With the microphone on, people talking nearby can be heard as requests, so turn it off in a noisy room.

## The natural voices

Optional, under **Setup > Voice**: ten voices that speak Indonesian and English, five women and five men. Choose one there to hear it. They need Apple silicon, download about 0.5 GB, and run on your Mac without the internet, usually faster than you can listen. Until then, and for other languages, Wingmate uses the Mac's own voice.

They are made by [Supertone](https://huggingface.co/Supertone/supertonic-3) and free, also for commercial use, but their license forbids some uses, such as pretending to be someone else: see [`voice/LICENSES.md`](voice/LICENSES.md).

## Connect an AI

Any MCP client works with the command `~/.local/bin/wingmate mcp` (write the full path):

```json
{ "mcpServers": { "wingmate": { "command": "/Users/NAME/.local/bin/wingmate", "args": ["mcp"] } } }
```

### The AI you talk to

**Setup** looks for what is on your Mac and lists it: Claude Code, Codex (from the ChatGPT app or its command), Qwen Code, Gemini CLI, and models in Ollama, LM Studio, Jan or llama.cpp while those are running. Pick one there. `wingmate models` prints the same list. A local model has to support tools.

For a model somewhere else, put its address in `~/.config/wingmate/config.json`, with `"apiKeyFile"` if it needs a key:

```json
{ "api": "http://192.168.1.20:8000/v1", "model": "qwen3:30b", "vision": false, "context": 40000 }
```

An AI that only has a terminal can use `wingmate call look '{"app":"Safari"}'`. [`skills/wingmate/SKILL.md`](skills/wingmate/SKILL.md) teaches an AI how to use Wingmate well.

## How it works

Wingmate reads windows through the Accessibility API as text: names of buttons, fields and contents. Pictures are only used when an app shows too little. An AI sends up to 40 steps at once and gets back only what changed. Rules such as "when this text appears, click that" run on the Mac within a fraction of a second. It is dependency-free Swift.

It works step by step, not on live video, so it is not for fast games. It cannot work behind a locked screen.

## Safety

- Off until you press Start. Your own typing or clicking cancels the remaining steps.
- Send, delete, pay and similar buttons ask first; no answer means no. This goes by the button's label in Indonesian and English, so it can miss some.
- Password managers cannot be read, and password fields are hidden. You type passwords yourself.
- Terminals, code editors, System Settings and AI desktop apps can be seen but not operated.
- **Activity** keeps the last 300 actions on your Mac. Typed text is not kept, only its length.

What is read from the screen is sent to the AI you use. Text on the screen can try to mislead an AI. A program with full access to your account could fake the Start switch. Away mode is not as safe as a real lock.

## Contributing

Everyone is welcome, beginners too: see [`CONTRIBUTING.md`](CONTRIBUTING.md). Most needed right now: people who try it on real Windows and Linux machines.

Made by The Hushed Nest. Inspired by OpenAI's Skydive; independent, and not affiliated with any AI company. For a bigger community and more model providers, look at [Freefall](https://github.com/walidboulanouar/freefall).

## Uninstall

```sh
rm -r ~/.local/bin/wingmate ~/Applications/Wingmate.app "$HOME/Library/Application Support/Wingmate"
```

Then remove `wingmate` from your AI's MCP settings.

## License

Code: [MIT](LICENSE). The natural voices are downloaded separately and have their own license: [`voice/LICENSES.md`](voice/LICENSES.md).

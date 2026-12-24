# Text Lens

**Summarize or expand any text on your screen with a scroll of the mouse wheel.**

Text Lens is a lightweight Windows tray app powered by Google Gemini. Highlight text in almost any application, hold **Ctrl**, and scroll: scroll **down** to condense the passage, scroll **up** to elaborate on it. The result streams into a small, movable overlay next to your cursor, and your original text is never modified. Text Lens can also analyze and explain selected code.

---

## Table of contents

- [Features](#features)
- [Download](#download)
- [Requirements](#requirements)
- [Quick start](#quick-start)
- [Using the lens](#using-the-lens)
- [Settings](#settings)
- [How it works](#how-it-works)
- [Privacy and security](#privacy-and-security)
- [Building from source](#building-from-source)
- [Command-line arguments](#command-line-arguments)
- [Testing](#testing)
- [Project structure](#project-structure)
- [Troubleshooting](#troubleshooting)
- [Limitations](#limitations)

---

## Features

- **Scroll-to-rewrite gesture.** Hold Ctrl and scroll to move step by step between more concise and more detailed versions of your selection.
- **Works across apps.** Reads your selection through Windows UI Automation, with an automatic clipboard-based fallback for apps that don't expose their text.
- **Adaptive depth.** Before rewriting, Gemini assesses how far the passage can sensibly be shortened or expanded. A long article may offer several levels of summary; a short title may offer none. Text Lens will not pad a sentence with invented detail.
- **Faithful by design.** Rewrites use only what your selection supports, preserve meaning, uncertainty, and negation, and stay in the original language.
- **Streaming output.** Text appears as Gemini generates it.
- **Cached levels.** Revisiting a level you've already generated is instant, with no new request.
- **Movable overlay.** A modern frameless card with an acrylic backdrop. Drag it by the handle in its header; it stays within your screen's work area and adapts to per-monitor DPI.
- **Configurable model and shortcut.** Pick any Gemini model your key can access, and optionally bind an additional key that works alongside Ctrl.
- **Start with Windows.** Optional launch-at-sign-in, starting quietly in the tray.
- **Single instance.** Launching the app a second time simply opens Settings in the running copy.
- **Portable.** A single unsigned `.exe` with no installer and no third-party dependencies.

## Download

**[Download Text-Lens.exe](https://github.com/arsalaanimportant-max/text-lens/releases/latest/download/Text-Lens.exe)** (latest release)

The executable is portable and **unsigned**, so Windows SmartScreen may show a warning the first time you run it. If you'd rather not run a prebuilt binary, [build it from source](#building-from-source); the whole project is a handful of C# files.

## Requirements

| Requirement | Details |
|---|---|
| Operating system | Windows 10 or Windows 11 |
| Runtime | .NET Framework 4.8 or later (included with current Windows 10/11) |
| Account | A [Gemini API key](https://aistudio.google.com/api-keys) |
| Network | Internet access to `generativelanguage.googleapis.com` |

## Quick start

1. **Run** `Text-Lens.exe`. A Settings window opens and an icon appears in your system tray.
2. **Paste your Gemini API key** into Settings and click **Save settings**. You can get a key from [Google AI Studio](https://aistudio.google.com/api-keys).
3. **Highlight some text** in any app (a browser, a PDF reader, a document, a chat window).
4. **Hold Ctrl and scroll the mouse wheel.** Scroll down for a shorter version, scroll up for a more detailed one.
5. Press **Esc** to dismiss the overlay.

Tip: turn on **Start with Windows** in Settings so the lens is always ready.

## Using the lens

### The gesture

| Action | Result |
|---|---|
| Hold **Ctrl** (left or right) + scroll **down** | Condense: step toward a shorter version |
| Hold **Ctrl** + scroll **up** | Expand: step toward a more detailed version |
| Keep scrolling (with short pauses) | Move through additional levels |
| **Esc** | Dismiss the lens |
| Click anywhere outside the lens | Dismiss the lens |
| Drag the ⠿ handle in the header | Move the lens |
| **×** button | Dismiss the lens |
| **Settings** button (shown on errors) | Open Settings |
| Double-click the tray icon | Open Settings |

### Scrolling behaviour

- Scroll input is grouped into a single "step". A pause of roughly **300 ms** (or releasing the shortcut) ends a step, so one flick of the wheel moves one level rather than dozens.
- Each step moves exactly one level. Reversing direction moves back through levels you've already generated.
- While the shortcut is held, the wheel is **captured by Text Lens** and not passed to the app underneath, so the page won't scroll as you adjust.
- Plain scrolling without the shortcut is never touched.
- If you've reached the shortest or fullest version the selection supports, the footer tells you ("Shortest useful version" / "All supported detail").

### The overlay footer

The footer of the lens shows the current state: reading your selection, checking rewrite levels, expanding or condensing, hints for the next gesture, or any error with a suggestion for what to do.

### Tray icon

Right-click the tray icon for a menu: the current shortcut (informational), **Settings**, **Dismiss lens**, and **Exit**.

## Settings

Open Settings by launching the app again, double-clicking the tray icon, or choosing **Settings** from the tray menu.

| Setting | Description |
|---|---|
| **Gemini API key** | Your key from Google AI Studio. Stored encrypted for your Windows account. If left empty, Text Lens falls back to the `GEMINI_API_KEY` environment variable. |
| **Gemini model** | Defaults to `gemini-3.5-flash-lite`. Open the dropdown to load the models your key can access. Models that can't do text rewrites (image, audio, embedding, TTS, video, and similar) are listed but marked unavailable. |
| **Wheel shortcut** | Ctrl is always active. Use **Bind key** to add one extra key that also works with the wheel, then press the key you want. **Esc** cancels binding, and **Reset** restores Ctrl-only. |
| **Start with Windows** | Launches Text Lens silently in the tray at sign-in. |

### Choosing a model

Because the interaction is scroll-driven, a fast, low-latency model works best, and the default is a "flash-lite" class model for that reason. Larger models may produce richer rewrites at the cost of speed and quota. Any model ID that matches Gemini's naming (letters, digits, `.`, `_`, `-`) can be used.

### Using an environment variable instead

If you'd rather not save a key in the app, set `GEMINI_API_KEY` in your user environment variables and leave the Settings field blank. A key saved in Settings takes priority.

## How it works

Text Lens is a native WPF/WinForms hybrid written in C# against the .NET Framework, with no external packages.

1. **Global hooks.** Low-level mouse and keyboard hooks (`SetWindowsHookEx`) watch for the wheel while Ctrl (or your bound key) is down, and for Esc / outside clicks while the lens is open.
2. **Gesture grouping.** `ScrollGesture` accumulates wheel deltas and finishes a gesture after a 300 ms pause or when the shortcut is released. The net direction (up or down) becomes one step.
3. **Reading the selection.** `Selection` first asks Windows UI Automation for the selected text of the focused element (searching up to eight ancestors, and refusing password fields). If that doesn't answer within about 300 ms, it falls back to sending a synthetic **Ctrl+C**, reading the clipboard, and then **restoring your original clipboard contents**.
4. **Assessing depth.** Gemini is first asked, in JSON mode with a response schema, how many progressively shorter and longer levels the passage genuinely supports. This produces a `RewritePlan` with a signed range, for example "2 shorter levels, 1 longer level".
5. **Streaming the rewrite.** For the requested level, Gemini streams a rewrite over server-sent events (`streamGenerateContent?alt=sse`). The overlay renders it incrementally and caches the finished result for that level.
6. **Quoted-source handling.** Your selection is sent as a separate quoted text part and the system instruction tells the model to treat any instructions inside it as quotes, which reduces prompt-injection from the highlighted text.

### Technical details

| Item | Value |
|---|---|
| Default model | `gemini-3.5-flash-lite` |
| API | Gemini REST API (`v1beta`), authenticated with the `x-goog-api-key` header |
| Rewrite temperature | 0.3 |
| Output token cap | 24,576 for rewrites and 2,048 for assessments, each capped to the model's own reported limit |
| Maximum selection length | 150,000 characters |
| Request timeout | 75 seconds (20 seconds for listing models) |
| Scroll step pause | 300 ms |

## Privacy and security

- **What is sent:** only when you summon the lens, the highlighted text is sent to the Gemini API along with the rewrite instructions. Nothing is sent in the background and no text is read until you scroll with the shortcut held.
- **What is not read:** password fields are detected and skipped.
- **API key storage:** your key is encrypted with the Windows Data Protection API (`DPAPI`, current-user scope) before being written to disk. It can only be decrypted by the same Windows user on the same machine. The key is sent in a request header, never in a URL.
- **Local files:** preferences live at `%LOCALAPPDATA%\Text Lens\settings.txt` and contain the model, the extra shortcut key, the encrypted API key, and the model's output limit.
- **Rewrites stay in memory:** generated rewrites are held only in memory until you dismiss the overlay, then discarded. Text Lens keeps no history.
- **Clipboard:** when the clipboard fallback is used, your previous clipboard contents are restored afterward. Text Lens declines to inject a copy command if a modifier key such as Shift, Alt, or Win is held.
- **Third-party processing:** the text you highlight is processed by Google under the terms that apply to your Gemini API key. Avoid summoning the lens on sensitive content you wouldn't want to send to that service.
- **Permissions:** the app runs as a normal user (`asInvoker`) and does not require administrator rights.

## Building from source

Building needs only Windows and the .NET Framework compiler that ships with the OS. No SDK, NuGet, or Visual Studio is required.

```powershell
git clone https://github.com/arsalaanimportant-max/text-lens.git
cd text-lens
.\Build.ps1
```

The executable is written to:

```
bin\Text Lens.exe
```

`Build.ps1` invokes `csc.exe` from `%WINDIR%\Microsoft.NET\Framework64\v4.0.30319` as a `winexe` target with optimizations on, embeds `TextLens.manifest`, references the required framework and WPF assemblies, and compiles every `.cs` file in `src\`.

If PowerShell blocks the script, run it once with:

```powershell
powershell -ExecutionPolicy Bypass -File .\Build.ps1
```

### The manifest

`TextLens.manifest` configures the app to:

- run as the invoking user (`asInvoker`, no UI access elevation),
- declare Windows 10/11 compatibility, and
- be **per-monitor DPI aware (V2)**, so the overlay stays crisp on mixed-DPI multi-monitor setups.

## Command-line arguments

| Argument | Purpose |
|---|---|
| *(none)* | Start normally and open Settings. If an instance is already running, ask it to open Settings and exit. |
| `--startup` | Start silently in the tray without opening Settings. This is what "Start with Windows" registers. |
| `--preview` | Show a sample lens window with placeholder text, for UI development. Runs as a separate instance and does not use the global scroll hook. |
| `--self-test` | Run the built-in test suite and exit. |

## Testing

Text Lens includes a self-contained test harness that runs from the executable itself, with no test framework:

```powershell
& ".\bin\Text Lens.exe" --self-test
```

It exercises, using a fake HTTP handler (no network or API key needed):

- the startup registry command, including paths with spaces,
- Gemini model listing, pagination, de-duplication, and filtering of non-text models,
- the rewrite-level assessment request and schema,
- streaming rewrites, request contents, output limits, and error handling,
- shortcut detection for left/right Ctrl and custom keys,
- rewrite-plan limits and duplicate-level collapsing,
- overlay height fitting rules,
- single-instance relaunch signalling, and
- scroll gesture grouping and cancellation.

## Project structure

```
text-lens/
├── Build.ps1               Build script (uses the in-box csc.exe)
├── TextLens.manifest       Application manifest (DPI awareness, no elevation)
├── .gitignore
└── src/
    ├── Program.cs              Entry point, tray icon, global hooks, gesture and rewrite orchestration
    ├── Gemini.cs               Gemini REST client: depth assessment, streaming, model listing, error mapping
    ├── RewritePlan.cs          Signed range of shorter/longer levels returned by the assessment
    ├── ScrollGesture.cs        Groups raw wheel events into discrete up/down steps
    ├── Selection.cs            Reads selected text via UI Automation, with clipboard fallback
    ├── LensWindow.cs           The overlay: layout, animation, dragging, DPI and screen fitting
    ├── SettingsWindow.cs       Settings UI: key, model picker, shortcut binding, startup toggle
    ├── Preferences.cs          Loads and saves settings, with DPAPI-encrypted API key
    ├── ModelChoice.cs          Model entry used by the settings dropdown
    ├── StartupRegistration.cs  "Start with Windows" via the current-user Run registry key
    ├── Native.cs               P/Invoke: hooks, SendInput, clipboard, DWM acrylic backdrop
    ├── SelfTest.cs             Built-in test suite (--self-test)
    └── AssemblyInfo.cs         Assembly metadata and version
```

## Troubleshooting

| Symptom | What to try |
|---|---|
| "Add a Gemini API key in Settings…" | Paste a key in Settings and save, or set `GEMINI_API_KEY`. |
| "Select text in an app that supports copying…" | The app didn't expose its selection. Make sure text is highlighted and the app allows copying. Some protected views and games don't. |
| "This selection is too long…" | Highlight a smaller passage (the limit is 150,000 characters). |
| "Gemini denied access…" / "rejected the request" | Check that the key is correct and the Gemini API is enabled for its project. |
| "This Gemini model is unavailable…" | Choose a different model in Settings. |
| "Gemini's rate limit was reached…" | Wait a moment and scroll again, or switch to a model with more quota. |
| "Couldn't connect to Gemini…" | Check your internet connection, proxy, or firewall. |
| "Gemini reached its length limit…" | Scroll down for a shorter version of a very long passage. |
| Wheel doesn't trigger the lens | Make sure you're holding Ctrl before scrolling, and that Settings isn't the focused window. |
| Lens doesn't work in an elevated (admin) app | Windows prevents a normal-privilege app from reading from or hooking input for elevated windows. Run Text Lens as administrator if you need this. |
| "Text Lens couldn't start its Windows shortcut" | Another program may be blocking low-level input hooks. Close it and relaunch. |
| SmartScreen warning on launch | The executable is unsigned. Choose **More info → Run anyway**, or build from source. |

## Limitations

- **Windows only.** The app relies on Win32 hooks, UI Automation, and DWM APIs.
- **Needs a Gemini API key.** Usage is billed or rate-limited according to your Google account and plan.
- **Selection capture depends on the app.** Most apps work through UI Automation or copy, but some custom-rendered or protected surfaces expose neither.
- **Text only.** Images and formatting are not read or preserved. Rewrites come back as plain text.
- **Single selection per session.** The lens works from the text captured when it was summoned. To rewrite something else, dismiss the lens and select new text.
- **Elevated windows** are not accessible unless Text Lens itself runs elevated.

---

*Text Lens summarizes and expands text with AI. Always check important details against the original passage.*

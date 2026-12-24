# Text Lens

Text Lens is a Windows tray app that summarizes selected text or expands it with more detail using Gemini. It can also analyze and explain selected code. Rewrites appear in a movable overlay and use the original selection as their source.

## Download

**[Download Text-Lens.exe](https://github.com/arsalaanimportant-max/text-lens/releases/latest/download/Text-Lens.exe)** for Windows 10 or 11 with .NET Framework 4.8 or later. It’s a portable, unsigned executable.

## Get started

1. Run Text Lens, paste a [Gemini API key](https://aistudio.google.com/api-keys) into Settings, and save.
2. Highlight text and hold **Ctrl** (either key) while scrolling. **Scroll down** to summarize or **up** to add detail. Pause briefly between adjustments.
3. Press **Esc** to dismiss the overlay. Double-click the tray icon to reopen Settings.

Enable **Start with Windows** in Settings to launch Text Lens at sign-in.

Text Lens sends the selection to Gemini when you summon it. Your API key is encrypted locally, and completed rewrites are kept in memory until you dismiss the overlay.

## Build from source

Run `.\Build.ps1` in PowerShell. The executable is written to `bin\Text Lens.exe`.

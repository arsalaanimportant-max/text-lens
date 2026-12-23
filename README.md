# Text Lens

Text Lens is a native Windows tray app for rewriting highlighted text with Gemini. The lens opens in the bottom-left corner of the monitor where you summon it, stays above the source app, and grows as text streams in.

## Run

1. Open the Text Lens desktop shortcut or `bin\Text Lens.exe`. Either opens Settings even if Text Lens is already running.
2. Paste a Gemini API key into Settings, choose a model from the dropdown, and save. The dropdown lists the Gemini models available to that key and marks models that cannot be used for rewrites. You can also set the `GEMINI_API_KEY` environment variable before launch. [Google AI Studio](https://aistudio.google.com/api-keys)
3. Highlight text, hold **Right Ctrl**, and scroll. **Up** expands the rewrite with more detail. **Down** condenses it. The lens fits the rewritten text.
4. Keep the shortcut held for each adjustment. A continuous scroll counts once when you pause for 300 ms or release the shortcut. Ordinary scrolling works as usual, including scrolling through a long rewrite inside the lens.
5. Drag the lens by its header to move it. It remembers the new spot until you exit the app. Press **Esc** or click outside to dismiss it. Double-click the tray icon to reopen Settings.

Turn on **Start with Windows** in Settings to launch Text Lens in the tray at sign-in. The switch applies immediately.

If Windows receives your **Fn** key as a regular key event, choose **Bind a key** in Settings and press Fn. A keyboard configured to report **F24** already works. Windows cannot detect Fn on many keyboards because their firmware handles it. [Microsoft keyboard documentation](https://learn.microsoft.com/windows/powertoys/keyboard-manager)

The app reads selected text through Windows accessibility when available and temporarily copies it for apps that only expose a copy command. Browsers and PDF readers need a selectable text layer. Windows may block copying from apps running with elevated privileges.

Every rewrite request contains the same original passage, the signed gesture count, and the latest direction. A completed gesture replaces any rewrite still in progress. A new selection starts a new session. Summoning the lens sends the highlighted text to Google. Settings store a saved API key encrypted for the current Windows user.

Gemini assesses the selection once to find distinct, source-supported levels of compression and expansion. A long article may have several useful summaries. A title with accompanying context can be expanded using that context. A simple sentence may already be at both limits. Gestures past either limit keep the current level and send no new request.

Completed rewrites are cached in memory while the lens is open. Returning to a visited level shows the same text without another Gemini request. Dismissing the lens clears the cache.

## Build and verify

Run `.\Build.ps1` in PowerShell. It uses the .NET Framework compiler included with Windows and writes the executable to `bin\Text Lens.exe`.

```powershell
$app = Join-Path $PWD 'bin\Text Lens.exe'
$report = Join-Path $PWD 'bin\self-test.txt'
$test = Start-Process $app -ArgumentList @('--self-test', ('"' + $report + '"')) -Wait -PassThru
Get-Content -LiteralPath $report
$test.ExitCode
```

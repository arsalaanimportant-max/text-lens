using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace TextLens
{
    internal sealed class Program : IDisposable
    {
        private readonly Application app;
        private readonly Forms.NotifyIcon tray;
        private readonly Forms.ToolStripMenuItem hint;
        private readonly LensWindow lens;
        private readonly Gemini gemini = new Gemini();
        private readonly Native.Hook mouseCallback, keyboardCallback;
        private readonly DispatcherTimer scrollPause, render;
        private readonly ScrollGesture gesture = new ScrollGesture();
        private readonly Dictionary<int, string> rewrites = new Dictionary<int, string>();
        private SettingsWindow settings;
        private Preferences preferences;
        private IntPtr mouseHook, keyboardHook;
        private CancellationTokenSource preparation, generation;
        private string original;
        private RewritePlan plan;
        private StringBuilder streamed;
        private string footer, renderedText;
        private int depth, direction, queuedGestures, scrollVersion;
        private bool active, displayingRewrite;
        private const string WheelHint = "Hold shortcut  ·  ↑ Explain  ·  ↓ Summarize";
        private static readonly Func<int, bool> IsKeyDown = Native.IsDown;
        private readonly bool preview;

        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--self-test") return SelfTest.Run(args);
            bool preview = args.Length > 0 && args[0] == "--preview";
            bool startup = args.Length > 0 && args[0] == StartupRegistration.LaunchArgument;
            bool first;
            string instanceName = preview ? "Local\\TextLens.Preview" : "Local\\TextLens.Desktop";
            using (var activation = CreateActivationEvent(instanceName))
            using (var instance = new Mutex(true, instanceName, out first))
            {
                if (!first)
                {
                    if (!startup) activation.Set();
                    return 0;
                }
                int ole = Native.OleInitialize(IntPtr.Zero);
                try
                {
                    var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                    using (var program = new Program(app, preview))
                    {
                        Action open = preview ? (Action)program.Preview : program.OpenSettings;
                        RegisteredWaitHandle listener = ThreadPool.RegisterWaitForSingleObject(activation,
                            (state, timedOut) => app.Dispatcher.BeginInvoke(open), null, Timeout.Infinite, false);
                        if (!startup) app.Dispatcher.BeginInvoke(open);
                        try { return app.Run(); }
                        finally { listener.Unregister(null); }
                    }
                }
                catch (Win32Exception failure)
                {
                    if (!startup)
                        MessageBox.Show("Text Lens couldn’t start its Windows shortcut. " + failure.Message, "Text Lens");
                    return 1;
                }
                finally
                {
                    if (ole >= 0) Native.OleUninitialize();
                }
            }
        }

        internal static EventWaitHandle CreateActivationEvent(string instanceName)
        {
            return new EventWaitHandle(false, EventResetMode.AutoReset, instanceName + ".Activate");
        }

        private Program(Application app, bool preview)
        {
            this.app = app;
            this.preview = preview;
            preferences = Preferences.Load();
            lens = new LensWindow(preview ? (Action)(() => app.Shutdown()) : Dismiss, OpenSettings);
            lens.ShowInTaskbar = preview;
            scrollPause = new DispatcherTimer { Interval = ScrollGesture.Pause };
            scrollPause.Tick += (sender, args) => FinishScroll();
            render = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(45) };
            render.Tick += (sender, args) => Render();

            mouseCallback = Mouse;
            keyboardCallback = Keyboard;
            mouseHook = Native.InstallHook(Native.MouseHook, mouseCallback);
            try { keyboardHook = Native.InstallHook(Native.KeyboardHook, keyboardCallback); }
            catch
            {
                Native.UnhookWindowsHookEx(mouseHook);
                throw;
            }

            var menu = new Forms.ContextMenuStrip();
            hint = new Forms.ToolStripMenuItem { Enabled = false };
            menu.Items.Add(hint);
            menu.Items.Add("Settings", null, (sender, args) => OpenSettings());
            menu.Items.Add("Dismiss lens", null, (sender, args) => Dismiss());
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("Exit", null, (sender, args) => app.Shutdown());
            tray = new Forms.NotifyIcon { Icon = System.Drawing.SystemIcons.Information, ContextMenuStrip = menu };
            tray.DoubleClick += (sender, args) => OpenSettings();
            UpdateTray();
            tray.Visible = true;
        }

        private void UpdateTray()
        {
            hint.Text = preferences.Shortcut + " + wheel";
            tray.Text = "Text Lens | " + hint.Text;
        }

        private IntPtr Mouse(int code, IntPtr message, IntPtr data)
        {
            if (code >= 0)
            {
                int kind = message.ToInt32();
                if (!preview && kind == Native.MouseWheel && !SettingsFocused && ShortcutHeld())
                {
                    var evt = (Native.MouseEvent)Marshal.PtrToStructure(data, typeof(Native.MouseEvent));
                    short delta = (short)(evt.Data >> 16);
                    if (delta != 0)
                    {
                        QueueStep(gesture.Add(delta, evt.Time, evt.Point, Native.GetForegroundWindow()));
                        scrollPause.Stop();
                        scrollPause.Start();
                    }
                    return new IntPtr(1);
                }
                if (kind == Native.LeftButtonDown && (active || gesture.Pending || queuedGestures > 0))
                {
                    var evt = (Native.MouseEvent)Marshal.PtrToStructure(data, typeof(Native.MouseEvent));
                    if (!lens.Contains(evt.Point))
                    {
                        ResetScroll();
                        app.Dispatcher.BeginInvoke(new Action(CloseLens));
                    }
                }
            }
            return Native.CallNextHookEx(mouseHook, code, message, data);
        }

        private IntPtr Keyboard(int code, IntPtr message, IntPtr data)
        {
            int kind = message.ToInt32();
            if (code >= 0 && (kind == Native.KeyDown || kind == Native.SystemKeyDown))
            {
                int key = Marshal.ReadInt32(data);
                if (settings != null && settings.Listening && settings.IsForeground)
                {
                    var window = settings;
                    app.Dispatcher.BeginInvoke(new Action(() => window.RecordKey(key)));
                    return new IntPtr(1);
                }
                if ((active || gesture.Pending || queuedGestures > 0) && key == Native.Escape)
                {
                    ResetScroll();
                    app.Dispatcher.BeginInvoke(new Action(CloseLens));
                    return new IntPtr(1);
                }
            }
            if (code >= 0 && gesture.Pending && (kind == Native.KeyUp || kind == Native.SystemKeyUp))
            {
                int released = Marshal.ReadInt32(data);
                if (released == Native.Control)
                    released = (Marshal.ReadInt32(data, 8) & 1) != 0 ? Native.RightControl : Native.LeftControl;
                if ((Native.IsControl(released) || released == preferences.ExtraKey) && !ShortcutHeld(released))
                    FinishScroll();
            }
            return Native.CallNextHookEx(keyboardHook, code, message, data);
        }

        private bool ShortcutHeld(int released = 0)
        {
            return Native.ShortcutHeld(preferences.ExtraKey, released, IsKeyDown);
        }

        private bool SettingsFocused
        {
            get { return settings != null && settings.IsForeground; }
        }

        private void FinishScroll()
        {
            scrollPause.Stop();
            QueueStep(gesture.Finish());
        }

        private void QueueStep(CompletedScroll? completed)
        {
            if (!completed.HasValue) return;
            int version = scrollVersion;
            queuedGestures++;
            app.Dispatcher.BeginInvoke(new Action(() =>
            {
                queuedGestures--;
                if (version == scrollVersion) Step(completed.Value);
            }));
        }

        private void ResetScroll()
        {
            scrollPause.Stop();
            gesture.Reset();
            scrollVersion++;
        }

        private void Step(CompletedScroll completed)
        {
            if (SettingsFocused) return;
            if ((!active || original == null) && completed.Foreground != Native.GetForegroundWindow()) return;
            if (!active)
            {
                active = true;
                depth = 0;
                lens.Present(completed.Point);
            }
            int requested = depth + completed.Direction;
            int next = plan == null ? requested : plan.Clamp(requested);
            if (plan != null && next == depth)
            {
                lens.UpdateFooter(DepthHint());
                return;
            }
            depth = next;
            direction = completed.Direction;
            if (plan != null) ShowDepth();
            else if (preparation == null) Prepare(completed.Foreground);
        }

        private async void Prepare(IntPtr source)
        {
            var operation = new CancellationTokenSource();
            preparation = operation;
            try
            {
                if (original == null)
                {
                    lens.Update("Reading your selection…", "Esc to dismiss", null);
                    string selected = await Selection.Read(source, operation.Token);
                    if (operation.IsCancellationRequested) return;
                    if (String.IsNullOrWhiteSpace(selected) || selected.Length > Selection.MaxLength)
                    {
                        depth = 0;
                        string message = String.IsNullOrWhiteSpace(selected)
                            ? "Select text in an app that supports copying, then summon the lens again."
                            : "This selection is too long. Highlight a smaller passage.";
                        lens.Update(message, "Esc to dismiss", null);
                        return;
                    }
                    original = selected;
                    rewrites[0] = selected;
                }
                if (String.IsNullOrWhiteSpace(preferences.ApiKey))
                {
                    depth = 0;
                    lens.Update("Add a Gemini API key in Settings to rewrite your selection.",
                        "Esc to dismiss", null, true);
                    return;
                }
                lens.Update("Gemini is checking how far this passage can be rewritten…", "Esc to dismiss", null);
                RewritePlan assessed = await gemini.Assess(preferences.ApiKey, preferences.Model, original, operation.Token,
                    preferences.ModelOutputLimit);
                if (operation.IsCancellationRequested) return;
                plan = assessed;
                depth = plan.Clamp(depth);
                ShowDepth();
            }
            catch (Exception failure)
            {
                if (!operation.IsCancellationRequested)
                {
                    depth = 0;
                    string error = failure is ExternalException
                        ? "Windows couldn’t read this selection. Scroll to try again."
                        : GeminiError(failure);
                    lens.Update(error, "Esc to dismiss", null, original != null);
                }
            }
            finally
            {
                if (preparation == operation) preparation = null;
                operation.Dispose();
            }
        }

        private void ShowDepth()
        {
            CancelGeneration();
            string cached;
            if (rewrites.TryGetValue(depth, out cached))
            {
                displayingRewrite = true;
                lens.UpdateStatus(DepthHint(), depth);
                lens.ShowRewrite(cached, true, true);
                return;
            }
            footer = direction > 0 ? "Expanding…" : "Condensing…";
            if (displayingRewrite)
            {
                lens.HoldHeight();
                lens.UpdateStatus(footer, depth);
            }
            else lens.Update("Gemini is reading your selection…", footer, depth);
            Generate();
        }

        private async void Generate()
        {
            int requestedDepth = depth;
            var operation = new CancellationTokenSource();
            generation = operation;
            var output = new StringBuilder();
            streamed = output;
            render.Start();
            try
            {
                await gemini.Stream(preferences.ApiKey, preferences.Model, original, requestedDepth, direction, plan.At(requestedDepth),
                    part => { lock (output) output.Append(part); }, operation.Token, preferences.ModelOutputLimit);
                if (generation == operation)
                {
                    render.Stop();
                    Render(true);
                    rewrites[requestedDepth] = renderedText;
                }
            }
            catch (Exception failure)
            {
                if (generation != operation) return;
                render.Stop();
                string error = GeminiError(failure);
                Render(true);
                if (displayingRewrite) lens.UpdateStatus(error, depth, true);
                else
                {
                    lens.Update(error, "Esc to dismiss", depth, true);
                }
            }
            finally
            {
                if (generation == operation) generation = null;
                operation.Dispose();
            }
        }

        private static string GeminiError(Exception failure)
        {
            if (failure is HttpRequestException || failure is System.IO.IOException)
                return "Couldn’t connect to Gemini. Scroll to try again.";
            if (failure is ArgumentException)
                return "Gemini returned an unreadable response. Scroll to try again.";
            if (failure is InvalidOperationException || failure is TimeoutException) return failure.Message;
            return "Gemini couldn’t complete the rewrite. Scroll to try again.";
        }

        private void Render(bool complete = false)
        {
            if (!active || streamed == null) return;
            int renderedLength = renderedText == null ? 0 : renderedText.Length;
            string text = null;
            lock (streamed)
            {
                if (streamed.Length != renderedLength) text = streamed.ToString();
            }
            if (text == null || (renderedLength == 0 && String.IsNullOrWhiteSpace(text)))
            {
                if (complete && displayingRewrite) lens.FinishRewrite();
                return;
            }
            bool first = renderedLength == 0;
            renderedText = text;
            displayingRewrite = true;
            if (first) lens.UpdateStatus(DepthHint(), depth);
            lens.ShowRewrite(text, first, complete);
        }

        private string DepthHint()
        {
            if (plan.Shortest == plan.MostDetailed) return "This selection has no meaningful shorter or longer version.";
            if (depth == plan.Shortest) return "Shortest useful version  ·  Hold shortcut + ↑ to expand";
            if (depth == plan.MostDetailed) return "All supported detail  ·  Hold shortcut + ↓ to condense";
            return WheelHint;
        }

        private void CancelGeneration()
        {
            render.Stop();
            var operation = generation;
            generation = null;
            streamed = null;
            renderedText = null;
            if (operation != null) operation.Cancel();
        }

        private void Dismiss()
        {
            active = false;
            ResetScroll();
            if (preparation != null) preparation.Cancel();
            preparation = null;
            CancelGeneration();
            rewrites.Clear();
            original = null;
            plan = null;
            displayingRewrite = false;
            if (lens.IsVisible) lens.Hide();
            lens.Clear();
        }

        private void CloseLens()
        {
            if (preview) app.Shutdown();
            else Dismiss();
        }

        private void OpenSettings()
        {
            Dismiss();
            if (settings != null)
            {
                if (settings.WindowState == WindowState.Minimized) settings.WindowState = WindowState.Normal;
                settings.Activate();
                return;
            }
            settings = new SettingsWindow(preferences, saved => { preferences = saved; UpdateTray(); });
            settings.Closed += (sender, args) => { settings = null; };
            settings.Show();
        }

        private void Preview()
        {
            active = true;
            lens.Present(new Native.Point());
            lens.Update("A city stays cooler when its streets have shade. Trees reduce the heat absorbed by pavement, " +
                "and their leaves cool the air as water evaporates. The strongest effect is usually close to the trees.",
                WheelHint, 1);
        }

        public void Dispose()
        {
            Dismiss();
            Native.UnhookWindowsHookEx(mouseHook);
            Native.UnhookWindowsHookEx(keyboardHook);
            tray.ContextMenuStrip.Dispose();
            tray.Dispose();
        }
    }
}

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace TextLens
{
    internal sealed class SettingsWindow : Window
    {
        private static readonly Brush background = LensWindow.Paint(19, 21, 27);
        private static readonly Brush surface = LensWindow.Paint(27, 30, 39);
        private static readonly Brush outline = LensWindow.Paint(66, 73, 91);
        private static readonly Brush ink = LensWindow.Paint(241, 243, 249);
        private static readonly Brush muted = LensWindow.Paint(169, 177, 195);
        private static readonly Brush accent = LensWindow.Paint(171, 187, 255);
        private static readonly Brush error = LensWindow.Paint(255, 158, 170);
        private readonly PasswordBox key;
        private readonly ComboBox model;
        private readonly TextBlock modelStatus;
        private readonly Gemini gemini = new Gemini();
        private CancellationTokenSource modelLoad;
        private bool modelsLoaded;
        private readonly Button learn;
        private readonly Button reset;
        private readonly TextBlock shortcut;
        private readonly TextBlock message;
        private int extraKey;
        internal bool Listening { get; private set; }

        internal SettingsWindow(Preferences current, Action<Preferences> apply)
        {
            extraKey = current.ExtraKey;
            Title = "Text Lens settings";
            Width = 466;
            MinWidth = 360;
            SizeToContent = SizeToContent.Height;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            MaxHeight = SystemParameters.WorkArea.Height;
            ResizeMode = ResizeMode.NoResize;
            Background = background;
            Foreground = ink;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 14;
            SourceInitialized += (sender, args) => ApplyTitleBar();

            var panel = new StackPanel { Margin = new Thickness(27, 23, 27, 22) };
            Content = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            panel.Children.Add(Text("Text Lens", 29, ink, true));
            var intro = Text("Rewrite highlighted text with Gemini.", 14, muted);
            intro.Margin = new Thickness(0, 4, 0, 21);
            panel.Children.Add(intro);

            message = Text("", 12, muted);
            key = new PasswordBox { Password = current.SavedKey, CaretBrush = ink, SelectionBrush = outline };
            model = ModelSelector();
            var savedModel = new ModelChoice(current.Model, current.Model, true, current.ModelOutputLimit);
            SetModelChoices(new ModelChoice[0], savedModel);
            modelStatus = Text("", 12, muted);
            modelStatus.Margin = new Thickness(0, 6, 0, 0);
            var keyLabel = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var linkLine = Text("", 12, accent);
            var link = new Hyperlink(new Run("Get an API key")) { Foreground = accent };
            link.Click += (sender, args) =>
            {
                try { Process.Start(new ProcessStartInfo("https://aistudio.google.com/api-keys") { UseShellExecute = true }); }
                catch (Win32Exception) { SetMessage("Open aistudio.google.com/api-keys in your browser.", true); }
            };
            linkLine.Inlines.Add(link);
            DockPanel.SetDock(linkLine, Dock.Right);
            keyLabel.Children.Add(linkLine);
            keyLabel.Children.Add(Text("Gemini API key", 13, ink, true));
            panel.Children.Add(keyLabel);
            panel.Children.Add(Input(key, "Gemini API key"));
            var privacy = Text("Highlighted text is sent to Gemini when you summon the lens.", 12, muted);
            privacy.Margin = new Thickness(0, 7, 0, 14);
            panel.Children.Add(privacy);
            var modelLabel = Text("Gemini model", 13, ink, true);
            modelLabel.Margin = new Thickness(0, 0, 0, 6);
            panel.Children.Add(modelLabel);
            panel.Children.Add(model);
            panel.Children.Add(modelStatus);
            SetModelStatus(String.IsNullOrWhiteSpace(CatalogKey()) ? "Enter an API key to load available models." : "");
            Loaded += (sender, args) => LoadModels();
            model.DropDownOpened += (sender, args) => LoadModels();
            key.PasswordChanged += (sender, args) =>
            {
                CancelModelLoad();
                modelsLoaded = false;
                var selected = model.SelectedItem as ModelChoice ?? savedModel;
                SetModelChoices(new ModelChoice[0], selected);
                SetModelStatus(String.IsNullOrWhiteSpace(CatalogKey()) ? "Enter an API key to load available models." :
                    "Open the dropdown to load models for this key.");
            };
            Closed += (sender, args) => CancelModelLoad();

            panel.Children.Add(Divider());
            shortcut = Text("", 12, muted);
            var shortcutRow = Row("Wheel shortcut", shortcut);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(actions, Dock.Right);
            shortcutRow.Children.Insert(0, actions);
            reset = ActionButton("Reset");
            reset.Margin = new Thickness(0, 0, 6, 0);
            reset.Click += (sender, args) => RecordKey(Native.F24);
            actions.Children.Add(reset);
            learn = ActionButton("Bind key");
            actions.Children.Add(learn);
            UpdateShortcut();
            learn.Click += (sender, args) =>
            {
                Listening = !Listening;
                UpdateShortcut();
                SetMessage(Listening ? "Press the key you want to bind. Esc cancels." : "");
            };
            panel.Children.Add(shortcutRow);
            Deactivated += (sender, args) =>
            {
                if (Listening) RecordKey(Native.Escape);
            };

            panel.Children.Add(Divider());
            var startupRow = Row("Start with Windows", Text("Launch in the tray when you sign in.", 12, muted));
            var startup = StartupSwitch();
            DockPanel.SetDock(startup, Dock.Right);
            startupRow.Children.Insert(0, startup);
            panel.Children.Add(startupRow);
            try { startup.IsChecked = StartupRegistration.IsEnabled(); }
            catch (Exception failure)
            {
                if (!IsStartupError(failure)) throw;
                startup.IsEnabled = false;
                SetMessage("Windows startup settings are unavailable.", true);
            }
            startup.Click += (sender, args) =>
            {
                bool enabled = startup.IsChecked == true;
                try
                {
                    StartupRegistration.SetEnabled(enabled);
                    SetMessage(enabled ? "Text Lens will start at your next sign-in." : "Start with Windows is off.");
                }
                catch (Exception failure)
                {
                    if (!IsStartupError(failure)) throw;
                    startup.IsChecked = !enabled;
                    SetMessage("Windows couldn’t change the startup setting.", true);
                }
            };

            panel.Children.Add(Divider());
            var footer = new DockPanel();
            var save = ActionButton("Save settings", true);
            save.IsDefault = true;
            DockPanel.SetDock(save, Dock.Right);
            footer.Children.Add(save);
            message.VerticalAlignment = VerticalAlignment.Center;
            message.Margin = new Thickness(0, 0, 12, 0);
            footer.Children.Add(message);
            panel.Children.Add(footer);
            save.Click += (sender, args) =>
            {
                var selected = model.SelectedItem as ModelChoice;
                if (selected == null || !selected.CanRewrite)
                {
                    SetMessage("Choose a Gemini model that supports text rewrites.", true);
                    return;
                }
                var next = new Preferences
                {
                    SavedKey = key.Password.Trim(), Model = selected.Id, ModelOutputLimit = selected.OutputLimit, ExtraKey = extraKey
                };
                if (next.SavedKey.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                {
                    SetMessage("Enter the Gemini API key on a single line.", true);
                    return;
                }
                try
                {
                    next.Save();
                    apply(next);
                    Close();
                }
                catch (Exception failure)
                {
                    if (!(failure is IOException) && !(failure is UnauthorizedAccessException) &&
                        !(failure is CryptographicException)) throw;
                    SetMessage("Windows couldn’t save these settings.", true);
                }
            };
        }

        internal bool IsForeground
        {
            get { return Native.GetForegroundWindow() == new WindowInteropHelper(this).Handle; }
        }

        private string CatalogKey()
        {
            string entered = key.Password.Trim();
            return entered.Length > 0 ? entered : Environment.GetEnvironmentVariable("GEMINI_API_KEY");
        }

        private async void LoadModels()
        {
            if (modelsLoaded || modelLoad != null) return;
            string apiKey = CatalogKey();
            if (String.IsNullOrWhiteSpace(apiKey)) return;
            if (apiKey.IndexOfAny(new[] { '\r', '\n' }) >= 0)
            {
                SetModelStatus("Enter the API key on a single line.", true);
                return;
            }
            var operation = new CancellationTokenSource();
            modelLoad = operation;
            SetModelStatus("Loading Gemini models…");
            try
            {
                List<ModelChoice> choices = await gemini.ListModels(apiKey, operation.Token);
                if (operation.IsCancellationRequested) return;
                var selected = model.SelectedItem as ModelChoice;
                SetModelChoices(choices, selected);
                modelsLoaded = true;
                SetModelStatus(choices.Exists(choice => choice.CanRewrite) ? "" : "This key returned no models for text rewrites.");
            }
            catch (Exception)
            {
                if (!operation.IsCancellationRequested)
                    SetModelStatus("Couldn’t load models. Check the key and reopen the dropdown to retry.", true);
            }
            finally
            {
                if (modelLoad == operation) modelLoad = null;
                operation.Dispose();
            }
        }

        private void SetModelChoices(IEnumerable<ModelChoice> catalog, ModelChoice selected)
        {
            string id = selected == null ? Gemini.DefaultModel : selected.Id;
            var choices = new List<ModelChoice>(catalog);
            var match = choices.Find(choice => String.Equals(choice.Id, id, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                match = selected ?? new ModelChoice(id, id);
                choices.Insert(0, match);
            }
            if (choices.Count == 1 && id != Gemini.DefaultModel)
                choices.Add(new ModelChoice(Gemini.DefaultModel, "Gemini 3.5 Flash-Lite"));
            model.ItemsSource = choices;
            model.SelectedItem = match;
        }

        private void SetModelStatus(string text, bool failed = false)
        {
            modelStatus.Text = text;
            modelStatus.Foreground = failed ? error : muted;
            modelStatus.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        private void CancelModelLoad()
        {
            var operation = modelLoad;
            modelLoad = null;
            if (operation != null) operation.Cancel();
        }

        internal void RecordKey(int value)
        {
            Listening = false;
            if (value != Native.Escape && value >= 8 && value <= 254) extraKey = value;
            UpdateShortcut();
            SetMessage("");
        }

        private void UpdateShortcut()
        {
            learn.Content = Listening ? "Listening…" : "Bind key";
            reset.Visibility = extraKey == Native.F24 ? Visibility.Collapsed : Visibility.Visible;
            shortcut.Text = extraKey == Native.F24
                ? "Right Ctrl + scroll"
                : "Right Ctrl or " + Preferences.KeyName(extraKey) + " + scroll";
        }

        private void ApplyTitleBar()
        {
            var handle = new WindowInteropHelper(this).Handle;
            int dark = 1;
            int caption = 0x001B1513;
            int text = 0x00F9F3F1;
            Native.DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));
            Native.DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
            Native.DwmSetWindowAttribute(handle, 36, ref text, sizeof(int));
        }

        private void SetMessage(string text, bool failed = false)
        {
            message.Text = text;
            message.Foreground = failed ? error : muted;
        }

        private static bool IsStartupError(Exception failure)
        {
            return failure is IOException || failure is UnauthorizedAccessException || failure is SecurityException;
        }

        private static TextBlock Text(string text, double size, Brush color, bool strong = false)
        {
            return new TextBlock
            {
                Text = text, FontSize = size, Foreground = color, TextWrapping = TextWrapping.Wrap,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal
            };
        }

        private static Control Input(Control input, string label)
        {
            input.Height = 35;
            input.Padding = new Thickness(10, 5, 10, 5);
            input.Background = surface;
            input.Foreground = ink;
            input.BorderBrush = outline;
            AutomationProperties.SetName(input, label);
            return input;
        }

        private static Border Divider()
        {
            return new Border { Height = 1, Background = outline, Opacity = 0.55, Margin = new Thickness(0, 17, 0, 17) };
        }

        private static DockPanel Row(string label, TextBlock detail)
        {
            var row = new DockPanel();
            var labels = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            labels.Children.Add(Text(label, 13, ink, true));
            detail.Margin = new Thickness(0, 3, 0, 0);
            labels.Children.Add(detail);
            row.Children.Add(labels);
            return row;
        }

        private static ComboBox ModelSelector()
        {
            var box = new ComboBox
            {
                Height = 35, MaxDropDownHeight = 270,
                Background = surface, Foreground = ink, BorderBrush = outline, IsTextSearchEnabled = true
            };
            AutomationProperties.SetName(box, "Gemini model");
            TextSearch.SetTextPath(box, "Label");

            var root = new FrameworkElementFactory(typeof(Grid));
            var toggle = new FrameworkElementFactory(typeof(ToggleButton));
            toggle.SetValue(FocusableProperty, false);
            toggle.SetValue(CursorProperty, Cursors.Hand);
            toggle.SetBinding(ToggleButton.IsCheckedProperty,
                new Binding("IsDropDownOpen") { RelativeSource = RelativeSource.TemplatedParent, Mode = BindingMode.TwoWay });
            var frame = new FrameworkElementFactory(typeof(Border), "Track");
            frame.SetValue(Border.BackgroundProperty, surface);
            frame.SetValue(Border.BorderBrushProperty, outline);
            frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            var parts = new FrameworkElementFactory(typeof(DockPanel));
            parts.SetValue(IsHitTestVisibleProperty, false);
            parts.SetValue(MarginProperty, new Thickness(10, 0, 10, 0));
            var arrow = new FrameworkElementFactory(typeof(TextBlock));
            arrow.SetValue(TextBlock.TextProperty, "▾");
            arrow.SetValue(TextBlock.ForegroundProperty, muted);
            arrow.SetValue(DockPanel.DockProperty, Dock.Right);
            arrow.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            parts.AppendChild(arrow);
            var selected = new FrameworkElementFactory(typeof(TextBlock));
            selected.SetBinding(TextBlock.TextProperty, new Binding("SelectedItem.Label")
            {
                RelativeSource = RelativeSource.TemplatedParent
            });
            selected.SetValue(TextBlock.ForegroundProperty, ink);
            selected.SetValue(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis);
            selected.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            selected.SetValue(MarginProperty, new Thickness(0, 0, 10, 0));
            parts.AppendChild(selected);
            var toggleTemplate = new ControlTemplate(typeof(ToggleButton)) { VisualTree = frame };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BorderBrushProperty, accent, "Track"));
            toggleTemplate.Triggers.Add(hover);
            toggle.SetValue(TemplateProperty, toggleTemplate);
            root.AppendChild(toggle);
            root.AppendChild(parts);

            var popup = new FrameworkElementFactory(typeof(Popup), "PART_Popup");
            popup.SetValue(Popup.PlacementProperty, PlacementMode.Bottom);
            popup.SetBinding(Popup.IsOpenProperty, new Binding("IsDropDownOpen")
            {
                RelativeSource = RelativeSource.TemplatedParent, Mode = BindingMode.TwoWay
            });
            var menu = new FrameworkElementFactory(typeof(Border));
            menu.SetValue(Border.BackgroundProperty, surface);
            menu.SetValue(Border.BorderBrushProperty, outline);
            menu.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            menu.SetBinding(MinWidthProperty, new Binding("ActualWidth") { RelativeSource = RelativeSource.TemplatedParent });
            menu.SetBinding(MaxHeightProperty, new Binding("MaxDropDownHeight") { RelativeSource = RelativeSource.TemplatedParent });
            var scroll = new FrameworkElementFactory(typeof(ScrollViewer));
            scroll.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
            scroll.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
            menu.AppendChild(scroll);
            popup.AppendChild(menu);
            root.AppendChild(popup);
            var template = new ControlTemplate(typeof(ComboBox)) { VisualTree = root };
            box.Template = template;

            var itemStyle = new Style(typeof(ComboBoxItem));
            itemStyle.Setters.Add(new Setter(IsEnabledProperty, new Binding("CanRewrite")));
            itemStyle.Setters.Add(new Setter(ToolTipProperty, new Binding("Id")));
            itemStyle.Setters.Add(new Setter(ToolTipService.ShowOnDisabledProperty, true));
            var item = new FrameworkElementFactory(typeof(Border), "Row");
            item.SetValue(Border.BackgroundProperty, Brushes.Transparent);
            item.SetValue(Border.PaddingProperty, new Thickness(11, 6, 11, 6));
            item.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
            var itemTemplate = new ControlTemplate(typeof(ComboBoxItem)) { VisualTree = item };
            var highlighted = new Trigger { Property = ComboBoxItem.IsHighlightedProperty, Value = true };
            highlighted.Setters.Add(new Setter(Border.BackgroundProperty, outline, "Row"));
            itemTemplate.Triggers.Add(highlighted);
            var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(OpacityProperty, 0.54, "Row"));
            itemTemplate.Triggers.Add(disabled);
            itemStyle.Setters.Add(new Setter(TemplateProperty, itemTemplate));
            box.ItemContainerStyle = itemStyle;
            return box;
        }

        private static Button ActionButton(string title, bool primary = false)
        {
            var button = new Button
            {
                Content = title, Background = primary ? accent : surface, Foreground = primary ? background : ink,
                FontSize = 13, FontWeight = FontWeights.SemiBold, Cursor = Cursors.Hand,
                Padding = primary ? new Thickness(14, 8, 14, 8) : new Thickness(11, 6, 11, 6)
            };
            var frame = new FrameworkElementFactory(typeof(Border), "Frame");
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            frame.SetValue(Border.BorderBrushProperty, primary ? accent : outline);
            frame.SetBinding(Border.BackgroundProperty, new Binding("Background") { RelativeSource = RelativeSource.TemplatedParent });
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetBinding(MarginProperty, new Binding("Padding") { RelativeSource = RelativeSource.TemplatedParent });
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            frame.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = frame };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            hover.Setters.Add(new Setter(Border.BackgroundProperty,
                primary ? LensWindow.Paint(195, 205, 255) : LensWindow.Paint(39, 44, 57), "Frame"));
            template.Triggers.Add(hover);
            var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, primary ? ink : accent, "Frame"));
            template.Triggers.Add(focus);
            button.Template = template;
            return button;
        }

        private static CheckBox StartupSwitch()
        {
            var toggle = new CheckBox { Width = 42, Height = 24, VerticalAlignment = VerticalAlignment.Center, Cursor = Cursors.Hand };
            AutomationProperties.SetName(toggle, "Start with Windows");
            var frame = new FrameworkElementFactory(typeof(Border), "Track");
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(12));
            frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            frame.SetValue(Border.BorderBrushProperty, outline);
            frame.SetValue(Border.BackgroundProperty, surface);
            var knob = new FrameworkElementFactory(typeof(Border), "Knob");
            knob.SetValue(WidthProperty, 14.0);
            knob.SetValue(HeightProperty, 14.0);
            knob.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
            knob.SetValue(Border.BackgroundProperty, muted);
            knob.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
            knob.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            knob.SetValue(MarginProperty, new Thickness(4, 0, 4, 0));
            frame.AppendChild(knob);
            var template = new ControlTemplate(typeof(CheckBox)) { VisualTree = frame };
            var on = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            on.Setters.Add(new Setter(Border.BackgroundProperty, accent, "Track"));
            on.Setters.Add(new Setter(Border.BackgroundProperty, background, "Knob"));
            on.Setters.Add(new Setter(HorizontalAlignmentProperty, HorizontalAlignment.Right, "Knob"));
            template.Triggers.Add(on);
            var focus = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
            focus.Setters.Add(new Setter(Border.BorderBrushProperty, ink, "Track"));
            template.Triggers.Add(focus);
            var disabled = new Trigger { Property = IsEnabledProperty, Value = false };
            disabled.Setters.Add(new Setter(OpacityProperty, 0.45, "Track"));
            template.Triggers.Add(disabled);
            toggle.Template = template;
            return toggle;
        }
    }
}

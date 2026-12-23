using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Forms = System.Windows.Forms;

namespace TextLens
{
    internal sealed class LensWindow : Window
    {
        private static readonly Brush ink = Paint(248, 249, 253);
        private static readonly Brush muted = Paint(207, 212, 225);
        private readonly Border card;
        private readonly TextBlock title;
        private readonly TextBlock content;
        private readonly TextBlock outgoing;
        private readonly TextBlock status;
        private readonly ScrollViewer scroll;
        private readonly Button configure;
        private readonly DispatcherTimer sizeTimer;
        private IntPtr handle;
        private Forms.Screen screen;
        private double targetHeight;
        private bool measuring, allowShrink = true;
        private int transition;
        private bool dragging, moved, positioned;
        private Native.Point dragStart, position;
        private Native.Rect dragBounds;

        internal LensWindow(Action dismiss, Action settings)
        {
            Title = "Text Lens";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ShowActivated = false;
            ShowInTaskbar = false;
            Topmost = true;
            Width = 440;
            Height = 145;
            Background = Brushes.Transparent;
            FontFamily = new FontFamily("Segoe UI");
            UseLayoutRounding = true;

            card = new Border
            {
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(1),
                BorderBrush = new LinearGradientBrush(Color.FromArgb(113, 231, 236, 255),
                    Color.FromArgb(46, 218, 227, 246), 90),
                Background = Paint(29, 32, 43),
                Padding = new Thickness(18, 12, 15, 13)
            };
            Content = card;
            var layout = new Grid();
            card.Child = layout;
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new DockPanel { LastChildFill = true, Margin = new Thickness(0, 0, 0, 11) };
            layout.Children.Add(header);
            var close = MakeButton("×", "Dismiss lens (Esc)");
            close.Width = 27;
            close.Click += (sender, args) => dismiss();
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            configure = MakeButton("Settings", "Gemini settings");
            configure.Click += (sender, args) => settings();
            configure.Visibility = Visibility.Collapsed;
            DockPanel.SetDock(configure, Dock.Right);
            header.Children.Add(configure);
            var grip = new StackPanel
            {
                Orientation = Orientation.Horizontal, Cursor = Cursors.SizeAll,
                Background = Brushes.Transparent, ToolTip = "Drag to move the lens"
            };
            grip.MouseLeftButtonDown += StartMove;
            grip.MouseMove += Move;
            grip.MouseLeftButtonUp += (sender, args) =>
            {
                if (!dragging) return;
                grip.ReleaseMouseCapture();
                args.Handled = true;
            };
            grip.LostMouseCapture += (sender, args) => EndMove();
            header.Children.Add(grip);
            var gripMark = Label("⠿", 14, Paint(157, 168, 192));
            gripMark.VerticalAlignment = VerticalAlignment.Center;
            gripMark.Margin = new Thickness(0, 0, 8, 0);
            grip.Children.Add(gripMark);
            title = Label("Text Lens", 13, ink);
            title.FontWeight = FontWeights.SemiBold;
            title.VerticalAlignment = VerticalAlignment.Center;
            grip.Children.Add(title);

            content = Passage("");
            content.Margin = new Thickness(0, 0, 9, 0);
            scroll = new ScrollViewer
            {
                Content = content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var viewport = new Grid { ClipToBounds = true };
            viewport.Children.Add(scroll);
            outgoing = Passage("");
            outgoing.Opacity = 0;
            var overlay = new Canvas { IsHitTestVisible = false };
            overlay.Children.Add(outgoing);
            viewport.Children.Add(overlay);
            Grid.SetRow(viewport, 1);
            layout.Children.Add(viewport);

            status = Label("", 11, muted);
            status.TextWrapping = TextWrapping.Wrap;
            var footer = new Border
            {
                Child = status,
                BorderBrush = new SolidColorBrush(Color.FromArgb(43, 223, 231, 249)),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Margin = new Thickness(0, 10, 0, 0),
                Padding = new Thickness(0, 8, 0, 0)
            };
            Grid.SetRow(footer, 2);
            layout.Children.Add(footer);

            sizeTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(35) };
            sizeTimer.Tick += (sender, args) => { sizeTimer.Stop(); Fit(); };
            SourceInitialized += (sender, args) => InitializeBackdrop();
            SizeChanged += (sender, args) => Anchor();
            DpiChanged += (sender, args) => { SizeForScreen(); ScheduleFit(); };
            Closing += delegate(object sender, CancelEventArgs args)
            {
                if (Application.Current.Dispatcher.HasShutdownStarted) return;
                args.Cancel = true;
                dismiss();
            };
        }

        internal void Present(Native.Point point)
        {
            screen = ScreenAt(positioned ? position : point);
            SizeForScreen();
            BeginAnimation(HeightProperty, null);
            Height = 145;
            targetHeight = Height;
            scroll.ScrollToTop();
            Anchor();
            if (!IsVisible) Show();
            ApplyBackdrop();
            Anchor();
            ScheduleFit();
        }

        internal bool Contains(Native.Point point)
        {
            Native.Rect rect;
            return IsVisible && handle != IntPtr.Zero && Native.GetWindowRect(handle, out rect) && rect.Contains(point);
        }

        internal void Update(string body, string footer, int? depth, bool showSettings = false)
        {
            ResetTransition();
            UpdateStatus(footer, depth, showSettings);
            allowShrink = true;
            content.Text = body;
            scroll.ScrollToTop();
            ScheduleFit();
        }

        internal void ShowRewrite(string body, bool first, bool complete)
        {
            if (first)
            {
                if (SystemParameters.ClientAreaAnimation && IsVisible && body != content.Text)
                    AnimateReplacement();
                scroll.ScrollToTop();
            }
            allowShrink = complete;
            content.Text = body;
            ScheduleFit();
        }

        internal void FinishRewrite()
        {
            allowShrink = true;
            ScheduleFit();
        }

        internal void HoldHeight()
        {
            allowShrink = false;
            targetHeight = Height;
            Height = targetHeight;
            BeginAnimation(HeightProperty, null);
        }

        internal void Clear()
        {
            sizeTimer.Stop();
            ResetTransition();
            BeginAnimation(HeightProperty, null);
            content.Text = "";
        }

        internal void UpdateStatus(string footer, int? depth, bool showSettings = false)
        {
            title.Text = depth.HasValue
                ? "Text Lens   /   " + depth.Value.ToString("+0;−0;0")
                : "Text Lens";
            configure.Visibility = showSettings ? Visibility.Visible : Visibility.Collapsed;
            UpdateFooter(footer);
        }

        internal void UpdateFooter(string footer)
        {
            status.Text = footer;
            ScheduleFit();
        }

        private void AnimateReplacement()
        {
            int version = ++transition;
            double opacity = content.Opacity;
            outgoing.BeginAnimation(OpacityProperty, null);
            if (content.ActualWidth > 0 && !String.IsNullOrEmpty(content.Text))
            {
                outgoing.Width = content.ActualWidth;
                outgoing.Text = content.Text;
                Canvas.SetTop(outgoing, -scroll.VerticalOffset);
                var fade = new DoubleAnimation(opacity, 0, TimeSpan.FromMilliseconds(115))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn },
                    FillBehavior = FillBehavior.Stop
                };
                fade.Completed += (sender, args) => { if (version == transition) outgoing.Text = ""; };
                outgoing.BeginAnimation(OpacityProperty, fade);
            }
            else outgoing.Text = "";

            var reveal = new DoubleAnimationUsingKeyFrames
            {
                FillBehavior = FillBehavior.Stop
            };
            reveal.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            reveal.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(48))));
            reveal.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(205)),
                new QuadraticEase { EasingMode = EasingMode.EaseOut }));
            content.BeginAnimation(OpacityProperty, reveal);
        }

        private void ResetTransition()
        {
            transition++;
            outgoing.BeginAnimation(OpacityProperty, null);
            outgoing.Text = "";
            content.BeginAnimation(OpacityProperty, null);
        }

        private void ScheduleFit()
        {
            if (IsVisible && !sizeTimer.IsEnabled) sizeTimer.Start();
        }

        private void InitializeBackdrop()
        {
            handle = new WindowInteropHelper(this).Handle;
            var source = HwndSource.FromHwnd(handle);
            source.AddHook(WindowMessage);
            int enabled = 1;
            int round = 2;
            Native.DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int));
            Native.DwmSetWindowAttribute(handle, 33, ref round, sizeof(int));
            source.CompositionTarget.BackgroundColor = Colors.Transparent;
            Anchor();
        }

        private void ApplyBackdrop()
        {
            if (handle == IntPtr.Zero || !IsVisible) return;
            object transparency = Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency", 1);
            bool glass = !SystemParameters.HighContrast && !Object.Equals(transparency, 0);
            int backdrop = 1; // Let the explicit accent own the effect.
            var margins = new Native.Margins();
            Native.DwmSetWindowAttribute(handle, 38, ref backdrop, sizeof(int));
            Native.DwmExtendFrameIntoClientArea(handle, ref margins);
            bool blurred = Native.SetAcrylicAccent(handle, glass) && glass;
            if (glass && !blurred)
            {
                backdrop = 3; // DWMSBT_TRANSIENTWINDOW
                margins.Left = -1;
                blurred = Native.DwmExtendFrameIntoClientArea(handle, ref margins) == 0 &&
                    Native.DwmSetWindowAttribute(handle, 38, ref backdrop, sizeof(int)) == 0;
            }
            card.Background = blurred
                ? (Brush)new LinearGradientBrush(Color.FromArgb(20, 209, 228, 255),
                    Color.FromArgb(62, 13, 18, 31), 120)
                : Paint(29, 32, 43);
        }

        private IntPtr WindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == 0x031E || message == 0x001A) // Composition or system settings changed.
                Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(ApplyBackdrop));
            if (message != 0x0021) return IntPtr.Zero;
            handled = true;
            return new IntPtr(3); // MA_NOACTIVATE keeps the selection in the source window.
        }

        private void SizeForScreen()
        {
            if (screen == null) return;
            Width = Math.Min(440, Math.Max(180, screen.WorkingArea.Width / VisualTreeHelper.GetDpi(this).DpiScaleX - 40));
        }

        private void Anchor()
        {
            Native.Rect rect;
            if (dragging || screen == null || handle == IntPtr.Zero || !Native.GetWindowRect(handle, out rect)) return;
            var area = screen.WorkingArea;
            var dpi = VisualTreeHelper.GetDpi(this);
            int width = rect.Right - rect.Left;
            int height = rect.Bottom - rect.Top;
            int x = positioned ? position.X : area.Left + (int)Math.Round(20 * dpi.DpiScaleX);
            int y = positioned ? position.Y : area.Bottom - height - (int)Math.Round(20 * dpi.DpiScaleY);
            x = Math.Max(area.Left, Math.Min(x, area.Right - width));
            y = Math.Max(area.Top, Math.Min(y, area.Bottom - height));
            if (rect.Left != x || rect.Top != y) PositionAt(x, y);
        }

        private void StartMove(object sender, MouseButtonEventArgs args)
        {
            if (!Native.GetCursorPos(out dragStart) || !Native.GetWindowRect(handle, out dragBounds)) return;
            dragging = ((UIElement)sender).CaptureMouse();
            moved = false;
            args.Handled = dragging;
        }

        private void Move(object sender, MouseEventArgs args)
        {
            Native.Point cursor;
            if (!dragging || args.LeftButton != MouseButtonState.Pressed || !Native.GetCursorPos(out cursor)) return;
            int dx = cursor.X - dragStart.X;
            int dy = cursor.Y - dragStart.Y;
            if (dx == 0 && dy == 0 && !moved) return;
            moved = true;
            PositionAt(dragBounds.Left + dx, dragBounds.Top + dy);
            args.Handled = true;
        }

        private void EndMove()
        {
            if (!dragging) return;
            dragging = false;
            Native.Rect rect;
            if (moved && Native.GetWindowRect(handle, out rect))
            {
                position = new Native.Point { X = rect.Left, Y = rect.Top };
                positioned = true;
                screen = ScreenAt(new Native.Point { X = (rect.Left + rect.Right) / 2, Y = rect.Top + 12 });
                SizeForScreen();
                Anchor();
                if (Native.GetWindowRect(handle, out rect))
                    position = new Native.Point { X = rect.Left, Y = rect.Top };
            }
            ScheduleFit();
        }

        private static Forms.Screen ScreenAt(Native.Point point)
        {
            return Forms.Screen.FromPoint(new System.Drawing.Point(point.X, point.Y));
        }

        private void PositionAt(int x, int y)
        {
            Native.SetWindowPos(handle, IntPtr.Zero, x, y, 0, 0, 0x0015); // no size, z-order change, or activation
        }

        private void Fit()
        {
            if (!IsVisible || measuring || dragging) return;
            measuring = true;
            try
            {
                double limit = (screen.WorkingArea.Height / VisualTreeHelper.GetDpi(this).DpiScaleY) * 0.68;
                var measure = Passage(content.Text);
                measure.Measure(new Size(Width - 45, limit));
                status.Measure(new Size(Width - 37, Double.PositiveInfinity));
                double next = FitHeight(measure.DesiredSize.Height + status.DesiredSize.Height + 85,
                    limit, targetHeight, allowShrink);
                if (next == targetHeight) return;
                double current = Height;
                targetHeight = next;
                Height = next;
                if (!SystemParameters.ClientAreaAnimation || Math.Abs(current - next) < 2)
                {
                    BeginAnimation(HeightProperty, null);
                    return;
                }
                BeginAnimation(HeightProperty, new DoubleAnimation(current, next, TimeSpan.FromMilliseconds(260))
                {
                    EasingFunction = new CubicEase { EasingMode = next < current ? EasingMode.EaseInOut : EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                }, HandoffBehavior.SnapshotAndReplace);
            }
            finally { measuring = false; }
        }

        internal static double FitHeight(double desired, double limit, double previous, bool shrink)
        {
            double fitted = Math.Max(117, Math.Ceiling(desired));
            if (!shrink) fitted = Math.Max(fitted, previous);
            return Math.Min(limit, fitted);
        }

        private TextBlock Passage(string text)
        {
            var passage = Label(text, 16, ink);
            passage.FontFamily = FontFamily;
            passage.LineHeight = 24;
            passage.TextWrapping = TextWrapping.Wrap;
            return passage;
        }

        internal static SolidColorBrush Paint(byte red, byte green, byte blue)
        {
            var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
            brush.Freeze();
            return brush;
        }

        private static TextBlock Label(string text, double size, Brush brush)
        {
            return new TextBlock { Text = text, FontSize = size, Foreground = brush };
        }

        private static Button MakeButton(string text, string tooltip)
        {
            var button = new Button
            {
                Content = text, ToolTip = tooltip, Foreground = ink, FontSize = 13, Height = 26,
                Margin = new Thickness(5, 0, 0, 0), Padding = new Thickness(6, 0, 6, 1),
                Focusable = false, Cursor = System.Windows.Input.Cursors.Hand
            };
            var border = new FrameworkElementFactory(typeof(Border));
            AutomationProperties.SetName(button, tooltip);
            border.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(25, 239, 239, 255)));
            var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
            presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            presenter.SetBinding(MarginProperty, new System.Windows.Data.Binding("Padding")
            {
                RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent
            });
            border.AppendChild(presenter);
            var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
            var hover = new Trigger { Property = IsMouseOverProperty, Value = true };
            border.Name = "ButtonBorder";
            hover.Setters.Add(new Setter(Border.BackgroundProperty, Paint(68, 71, 96), "ButtonBorder"));
            template.Triggers.Add(hover);
            button.Template = template;
            return button;
        }
    }
}

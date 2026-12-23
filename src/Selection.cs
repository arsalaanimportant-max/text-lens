using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Text;
using ClipboardObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace TextLens
{
    internal static class Selection
    {
        internal const int MaxLength = 150000;
        private static readonly SemaphoreSlim clipboardGate = new SemaphoreSlim(1, 1);

        internal static async Task<string> Read(IntPtr source, CancellationToken token)
        {
            if (source == IntPtr.Zero || Native.GetForegroundWindow() != source) return null;
            uint process;
            Native.GetWindowThreadProcessId(source, out process);
            Task<string> accessibility = Task.Run(() => ReadAccessible(process), token);
            await Task.WhenAny(accessibility, Task.Delay(300, token));
            token.ThrowIfCancellationRequested();
            if (accessibility.Status == TaskStatus.RanToCompletion && accessibility.Result != null)
                return accessibility.Result;

            await clipboardGate.WaitAsync(token);
            try
            {
                return await ReadByCopy(source, token);
            }
            finally
            {
                clipboardGate.Release();
            }
        }

        private static string ReadAccessible(uint process)
        {
            try
            {
                var element = AutomationElement.FocusedElement;
                for (int i = 0; i < 8 && element != null; i++)
                {
                    if (element.Current.ProcessId != process) break;
                    if (element.Current.IsPassword) return "";
                    object pattern;
                    if (element.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
                    {
                        TextPatternRange[] ranges = ((TextPattern)pattern).GetSelection();
                        if (ranges != null)
                        {
                            var passages = new List<string>();
                            int remaining = MaxLength + 1;
                            foreach (var range in ranges)
                            {
                                string passage = range.GetText(remaining);
                                if (String.IsNullOrWhiteSpace(passage)) continue;
                                passages.Add(passage);
                                remaining -= passage.Length;
                                if (remaining <= 0) break;
                            }
                            if (passages.Count > 0) return String.Join("\n", passages);
                        }
                    }
                    element = TreeWalker.RawViewWalker.GetParent(element);
                }
            }
            catch (ElementNotAvailableException) { }
            catch (InvalidOperationException) { }
            catch (COMException) { }
            catch (UnauthorizedAccessException) { }
            return null;
        }

        private static async Task<string> ReadByCopy(IntPtr source, CancellationToken token)
        {
            if (Native.GetForegroundWindow() != source) return null;
            ClipboardObject previous;
            uint before = Native.GetClipboardSequenceNumber();
            if (Native.OleGetClipboard(out previous) < 0 || before != Native.GetClipboardSequenceNumber())
                return null;
            if (!Native.SendCopy()) return null;

            uint copied = before;
            try
            {
                for (int i = 0; i < 30; i++)
                {
                    // Finish an in-flight copy even when the lens was dismissed, so it can be restored.
                    await Task.Delay(25);
                    uint current = Native.GetClipboardSequenceNumber();
                    if (current == before) continue;
                    if (Native.GetForegroundWindow() != source && !token.IsCancellationRequested) return null;
                    copied = current;
                    try
                    {
                        string text = Clipboard.GetText(TextDataFormat.UnicodeText);
                        copied = Native.GetClipboardSequenceNumber();
                        return token.IsCancellationRequested ? null : text;
                    }
                    catch (ExternalException) { }
                }
                return null;
            }
            finally
            {
                if (copied != before && Native.GetClipboardSequenceNumber() == copied)
                {
                    if (Native.OleSetClipboard(previous) >= 0 && previous != null)
                        Native.OleFlushClipboard();
                }
            }
        }
    }
}

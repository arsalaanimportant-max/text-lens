using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace TextLens
{
    internal static class Native
    {
        internal const int Control = 0x11;
        internal const int LeftControl = 0xA2;
        internal const int RightControl = 0xA3;
        internal const int F24 = 0x87;
        internal const int Escape = 0x1B;
        internal const int MouseWheel = 0x020A;
        internal const int LeftButtonDown = 0x0201;
        internal const int KeyDown = 0x0100;
        internal const int KeyUp = 0x0101;
        internal const int SystemKeyDown = 0x0104;
        internal const int SystemKeyUp = 0x0105;
        internal const int MouseHook = 14;
        internal const int KeyboardHook = 13;

        internal delegate IntPtr Hook(int code, IntPtr message, IntPtr data);

        [StructLayout(LayoutKind.Sequential)]
        internal struct Point
        {
            internal int X, Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Rect
        {
            internal int Left, Top, Right, Bottom;

            internal bool Contains(Point p)
            {
                return p.X >= Left && p.X < Right && p.Y >= Top && p.Y < Bottom;
            }
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseEvent
        {
            internal Point Point;
            internal uint Data, Flags, Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Input
        {
            internal uint Type;
            internal InputData Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        internal struct InputData
        {
            [FieldOffset(0)] internal KeyInput Keyboard;
            [FieldOffset(0)] internal MouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct KeyInput
        {
            internal ushort Key, Scan;
            internal uint Flags, Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct MouseInput
        {
            internal int X, Y;
            internal uint Data, Flags, Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        internal struct Margins
        {
            internal int Left, Right, Top, Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct AccentPolicy
        {
            internal int State, Flags;
            internal uint Color;
            internal int Animation;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct CompositionAttribute
        {
            internal int Attribute;
            internal IntPtr Data;
            internal UIntPtr Size;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr SetWindowsHookEx(int kind, Hook callback, IntPtr module, uint threadId);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32.dll")]
        internal static extern bool UnhookWindowsHookEx(IntPtr handle);
        [DllImport("user32.dll")]
        internal static extern IntPtr CallNextHookEx(IntPtr handle, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);
        [DllImport("user32.dll")]
        internal static extern uint GetClipboardSequenceNumber();
        [DllImport("ole32.dll")]
        internal static extern int OleInitialize(IntPtr reserved);
        [DllImport("ole32.dll")]
        internal static extern void OleUninitialize();
        [DllImport("ole32.dll")]
        internal static extern int OleGetClipboard(out IDataObject data);
        [DllImport("ole32.dll")]
        internal static extern int OleSetClipboard(IDataObject data);
        [DllImport("ole32.dll")]
        internal static extern int OleFlushClipboard();
        [DllImport("user32.dll")]
        private static extern uint SendInput(uint count, Input[] input, int size);
        [DllImport("user32.dll")]
        internal static extern bool GetWindowRect(IntPtr window, out Rect rect);
        [DllImport("user32.dll")]
        internal static extern bool GetCursorPos(out Point point);
        [DllImport("user32.dll")]
        internal static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("dwmapi.dll")]
        internal static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
        [DllImport("dwmapi.dll")]
        internal static extern int DwmExtendFrameIntoClientArea(IntPtr window, ref Margins margins);
        [DllImport("user32.dll")]
        private static extern bool SetWindowCompositionAttribute(IntPtr window, ref CompositionAttribute data);

        internal static bool SetAcrylicAccent(IntPtr window, bool enabled)
        {
            var accent = new AccentPolicy
            {
                State = enabled ? 4 : 0, // ACCENT_ENABLE_ACRYLICBLURBEHIND
                Color = 0x80282018 // Alpha, blue, green, red.
            };
            int size = Marshal.SizeOf(typeof(AccentPolicy));
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(accent, buffer, false);
                var data = new CompositionAttribute
                {
                    Attribute = 19, // WCA_ACCENT_POLICY
                    Data = buffer,
                    Size = new UIntPtr((uint)size)
                };
                return SetWindowCompositionAttribute(window, ref data);
            }
            catch (EntryPointNotFoundException) { return false; }
            finally { Marshal.FreeHGlobal(buffer); }
        }

        internal static IntPtr InstallHook(int kind, Hook callback)
        {
            IntPtr handle = SetWindowsHookEx(kind, callback, GetModuleHandle(null), 0);
            if (handle == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
            return handle;
        }

        internal static bool IsDown(int key)
        {
            return (GetAsyncKeyState(key) & 0x8000) != 0;
        }

        internal static bool IsControl(int key)
        {
            return key == Control || key == LeftControl || key == RightControl;
        }

        internal static bool ShortcutHeld(int extraKey, int released, Func<int, bool> isDown)
        {
            return (released != LeftControl && isDown(LeftControl)) ||
                (released != RightControl && isDown(RightControl)) ||
                (!IsControl(extraKey) && released != extraKey && isDown(extraKey));
        }

        internal static bool SendCopy()
        {
            // Avoid injecting a modified shortcut into the source application.
            if (IsDown(0x10) || IsDown(0x12) || IsDown(0x5B) || IsDown(0x5C) || IsDown(0x43))
                return false;

            bool controlHeld = IsDown(Control);
            Input[] input = controlHeld
                ? new[] { Keyboard(0x43, false), Keyboard(0x43, true) }
                : new[] { Keyboard(Control, false), Keyboard(0x43, false), Keyboard(0x43, true), Keyboard(Control, true) };
            return SendInput((uint)input.Length, input, Marshal.SizeOf(typeof(Input))) == input.Length;
        }

        private static Input Keyboard(ushort key, bool release)
        {
            return new Input
            {
                Type = 1,
                Data = new InputData { Keyboard = new KeyInput { Key = key, Flags = release ? 2u : 0u } }
            };
        }
    }
}

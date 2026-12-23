using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace TextLens
{
    internal static class StartupRegistration
    {
        internal const string LaunchArgument = "--startup";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "Text Lens";

        internal static bool IsEnabled()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && key.GetValue(ValueName) != null;
        }

        internal static void SetEnabled(bool enabled)
        {
            if (enabled)
            {
                string command = BuildCommand(Assembly.GetEntryAssembly().Location);
                using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
                    key.SetValue(ValueName, command, RegistryValueKind.String);
            }
            else
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (key != null) key.DeleteValue(ValueName, false);
                }
            }
        }

        internal static string BuildCommand(string executable)
        {
            string command = "\"" + executable + "\" " + LaunchArgument;
            if (command.Length > 260)
                throw new IOException("The app path is too long for Windows startup.");
            return command;
        }
    }
}

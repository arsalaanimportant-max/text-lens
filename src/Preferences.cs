using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace TextLens
{
    internal sealed class Preferences
    {
        private static readonly string directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Text Lens");
        private static readonly string path = Path.Combine(directory, "settings.txt");
        internal string SavedKey = "";
        internal string Model = Gemini.DefaultModel;
        internal int ModelOutputLimit;
        internal int ExtraKey = Native.F24;
        internal string ApiKey
        {
            get { return String.IsNullOrWhiteSpace(SavedKey) ? Environment.GetEnvironmentVariable("GEMINI_API_KEY") : SavedKey; }
        }

        internal string Shortcut
        {
            get { return ExtraKey == Native.F24 ? "Right Ctrl" : "Right Ctrl or " + KeyName(ExtraKey); }
        }

        internal static string KeyName(int key)
        {
            return key == Native.F24 ? "F24" : ((Keys)key).ToString();
        }

        internal static bool ValidModel(string value)
        {
            return Regex.IsMatch(value, @"\A[a-zA-Z0-9][a-zA-Z0-9._-]{0,79}\z");
        }

        internal static Preferences Load()
        {
            var result = new Preferences();
            try
            {
                if (!File.Exists(path)) return result;
                string[] lines = File.ReadAllLines(path);
                if (lines.Length > 0 && ValidModel(lines[0])) result.Model = lines[0];
                int key;
                if (lines.Length > 1 && Int32.TryParse(lines[1], out key) && key >= 8 && key <= 254)
                    result.ExtraKey = key;
                if (lines.Length > 2 && lines[2].Length > 0)
                    result.SavedKey = Encoding.UTF8.GetString(ProtectedData.Unprotect(
                        Convert.FromBase64String(lines[2]), null, DataProtectionScope.CurrentUser));
                int outputLimit;
                if (lines.Length > 3 && Int32.TryParse(lines[3], out outputLimit) && outputLimit > 0)
                    result.ModelOutputLimit = outputLimit;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (FormatException) { }
            catch (CryptographicException) { }
            return result;
        }

        internal void Save()
        {
            string encrypted = SavedKey.Length == 0 ? "" : Convert.ToBase64String(ProtectedData.Protect(
                Encoding.UTF8.GetBytes(SavedKey), null, DataProtectionScope.CurrentUser));
            Directory.CreateDirectory(directory);
            string temp = path + ".tmp";
            File.WriteAllLines(temp, new[] { Model, ExtraKey.ToString(), encrypted, ModelOutputLimit.ToString() });
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
    }
}

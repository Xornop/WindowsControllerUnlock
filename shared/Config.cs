using System;
using System.IO;
using System.Text.RegularExpressions;

namespace ControllerUnlock
{
    /// <summary>When the auto-lock watcher (ControllerUnlock.exe) starts.</summary>
    internal enum StartMode
    {
        /// <summary>Only when you start it yourself (default).</summary>
        Click,
        /// <summary>When you sign in to Windows (scheduled task).</summary>
        Boot,
        /// <summary>When a Sunshine stream starts (Sunshine global prep command).</summary>
        Sunshine,
    }

    /// <summary>Options shared by the Settings app (writes) and the watcher (reads).</summary>
    internal sealed class AppSettings
    {
        public StartMode StartMode = StartMode.Click;
        public int AutoLockDelaySeconds = 10;
    }

    internal static class Config
    {
        public const string DataDir = @"C:\ProgramData\ControllerUnlock";
        public static readonly string SecretPath = Path.Combine(DataDir, "secret.bin");
        public static readonly string SettingsPath = Path.Combine(DataDir, "settings.json");
        public static readonly string FlagPath = Path.Combine(DataDir, "unlocked.flag");
        public const string WatcherTaskName = "ControllerUnlockWatcher";

        public const int MinDelay = 3;
        public const int MaxDelay = 300;

        public static string StartModeName(StartMode m) =>
            m == StartMode.Boot ? "boot" : m == StartMode.Sunshine ? "sunshine" : "click";

        /// <summary>Reads settings.json; returns defaults for anything missing or unreadable.</summary>
        public static AppSettings LoadSettings()
        {
            var s = new AppSettings();
            string json;
            try
            {
                if (!File.Exists(SettingsPath)) return s;
                json = File.ReadAllText(SettingsPath);
            }
            catch (Exception)
            {
                return s;
            }

            Match m = Regex.Match(json, "\"startMode\"\\s*:\\s*\"(\\w+)\"", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                string v = m.Groups[1].Value.ToLowerInvariant();
                s.StartMode = v == "boot" ? StartMode.Boot : v == "sunshine" ? StartMode.Sunshine : StartMode.Click;
            }
            m = Regex.Match(json, "\"autoLockDelaySeconds\"\\s*:\\s*(\\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int d))
                s.AutoLockDelaySeconds = Math.Max(MinDelay, Math.Min(MaxDelay, d));
            return s;
        }
    }
}

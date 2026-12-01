using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.ServiceProcess;
using System.Text;
using System.Web.Script.Serialization;
using Microsoft.Win32;

namespace ControllerUnlock.Settings
{
    /// <summary>What the credential provider needs: stored in secret.bin (DPAPI, machine scope).</summary>
    internal sealed class Credentials
    {
        public string Domain = "";
        public string User = "";
        public string Password = "";
        public List<int> Combo = new List<int>();
    }

    internal static class Store
    {
        public const int MinComboLength = 4;   // the credential provider rejects shorter combos

        private const string ProviderKey =
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\Credential Providers\{1F2375E8-1F16-4704-8941-CD550E534686}";

        private static readonly SecurityIdentifier System = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        private static readonly SecurityIdentifier Admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        private static readonly SecurityIdentifier Users = new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null);

        /// <summary>ControllerUnlock.exe (the auto-lock watcher) sits next to this app.</summary>
        public static readonly string WatcherExe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ControllerUnlock.exe");

        // ------------------------------------------------------------------ status

        public static bool ProviderRegistered()
        {
            using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            using (var key = hklm.OpenSubKey(ProviderKey))
                return key != null;
        }

        public static bool WatcherRunning() => Process.GetProcessesByName("ControllerUnlock").Length > 0;

        /// <summary>Starts the watcher as the signed-in user (not elevated like this app).</summary>
        public static void StartWatcher()
        {
            if (!File.Exists(WatcherExe)) throw new FileNotFoundException("ControllerUnlock.exe was not found next to the Settings app.");
            // Explorer starts programs with the user's normal (non-elevated) rights.
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + WatcherExe + "\"") { UseShellExecute = false });
        }

        public static void StopWatcher()
        {
            foreach (Process p in Process.GetProcessesByName("ControllerUnlock"))
            {
                try { p.Kill(); p.WaitForExit(3000); }
                catch (Exception) { /* already gone */ }
                finally { p.Dispose(); }
            }
        }

        private static int RunHidden(string file, string args)
        {
            var psi = new ProcessStartInfo(file, args)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using (var p = Process.Start(psi))
            {
                p.StandardOutput.ReadToEnd();
                p.StandardError.ReadToEnd();
                p.WaitForExit(10000);
                return p.ExitCode;
            }
        }

        public static bool WatcherTaskExists()
        {
            try { return RunHidden("schtasks.exe", $"/Query /TN {Config.WatcherTaskName}") == 0; }
            catch (Exception) { return false; }
        }

        /// <summary>The sign-in task exists from installation; "Start at sign-in" just enables it.</summary>
        private static void SetWatcherTaskEnabled(bool enabled)
        {
            int rc = RunHidden("schtasks.exe", $"/Change /TN {Config.WatcherTaskName} {(enabled ? "/ENABLE" : "/DISABLE")}");
            if (rc != 0 && enabled)
                throw new InvalidOperationException("The sign-in task could not be enabled. Run the installer again to recreate it.");
        }

        // ------------------------------------------------------------------ secret.bin

        /// <summary>Returns null when nothing has been configured yet.</summary>
        public static Credentials LoadCredentials()
        {
            if (!File.Exists(Config.SecretPath)) return null;
            byte[] plain = ProtectedData.Unprotect(File.ReadAllBytes(Config.SecretPath), null, DataProtectionScope.LocalMachine);
            try
            {
                // Same format as the credential provider reads:
                // domain \n user \n password \n combo (hex masks, comma-separated)
                string[] lines = Encoding.UTF8.GetString(plain).Replace("\r", "").Split('\n');
                if (lines.Length < 4) throw new InvalidDataException("secret.bin has an unexpected format.");
                var c = new Credentials { Domain = lines[0], User = lines[1], Password = lines[2] };
                foreach (string part in lines[3].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                    c.Combo.Add(int.Parse(part.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                return c;
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        public static void SaveCredentials(Credentials c)
        {
            if (c.Combo.Count < MinComboLength) throw new ArgumentException($"The combo needs at least {MinComboLength} buttons.");
            foreach (string field in new[] { c.Domain, c.User, c.Password })
                if (field.IndexOf('\n') >= 0 || field.IndexOf('\r') >= 0) throw new ArgumentException("Line breaks are not allowed.");

            var combo = c.Combo.Select(m => m.ToString("X", CultureInfo.InvariantCulture));
            byte[] plain = Encoding.UTF8.GetBytes($"{c.Domain}\n{c.User}\n{c.Password}\n{string.Join(",", combo)}");
            byte[] blob;
            try
            {
                blob = ProtectedData.Protect(plain, null, DataProtectionScope.LocalMachine);
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }

            // Only SYSTEM (the credential provider) and Administrators may read it, from the moment it exists.
            var security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, AccessControlType.Allow));
            WriteFile(Config.SecretPath, blob, security);
        }

        public static void DeleteCredentials()
        {
            if (File.Exists(Config.SecretPath)) File.Delete(Config.SecretPath);
        }

        // ------------------------------------------------------------------ settings

        /// <summary>
        /// Saves settings.json and applies the start mode: enables/disables the sign-in task and
        /// adds/removes the Sunshine command. Returns true when Sunshine's config was changed.
        /// </summary>
        public static bool SaveSettings(AppSettings s)
        {
            bool sunshineChanged = false;
            if (s.StartMode == StartMode.Sunshine || Sunshine.ConfigPath() != null)
                sunshineChanged = Sunshine.SetCommand(s.StartMode == StartMode.Sunshine ? WatcherExe : null);
            SetWatcherTaskEnabled(s.StartMode == StartMode.Boot);

            string json = "{\r\n" +
                          $"  \"startMode\": \"{Config.StartModeName(s.StartMode)}\",\r\n" +
                          $"  \"autoLockDelaySeconds\": {s.AutoLockDelaySeconds.ToString(CultureInfo.InvariantCulture)}\r\n" +
                          "}\r\n";

            // The watcher runs as the signed-in user, so Users may read (not change) this file.
            var security = new FileSecurity();
            security.SetAccessRuleProtection(true, false);
            security.AddAccessRule(new FileSystemAccessRule(System, FileSystemRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(Admins, FileSystemRights.FullControl, AccessControlType.Allow));
            security.AddAccessRule(new FileSystemAccessRule(Users, FileSystemRights.ReadAndExecute, AccessControlType.Allow));
            WriteFile(Config.SettingsPath, Encoding.UTF8.GetBytes(json), security);
            return sunshineChanged;
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>Creates the file anew with the given ACL (an existing file would keep its old ACL).</summary>
        private static void WriteFile(string path, byte[] data, FileSecurity security)
        {
            if (!Directory.Exists(Config.DataDir))
                throw new DirectoryNotFoundException($"{Config.DataDir} does not exist. Install Controller Unlock first.");

            if (File.Exists(path))
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException($"{path} is a link; refusing to write through it.");
                File.Delete(path);
            }
            using (var fs = new FileStream(path, FileMode.CreateNew, FileSystemRights.Write, FileShare.None, 4096, FileOptions.WriteThrough, security))
                fs.Write(data, 0, data.Length);
        }
    }

    /// <summary>
    /// "Start when a Sunshine stream starts": adds a global prep command to Sunshine's config,
    /// which Sunshine runs (as the signed-in user) each time a stream starts.
    /// </summary>
    internal static class Sunshine
    {
        private const string Key = "global_prep_cmd";
        private const string Marker = "ControllerUnlock.exe";
        public const string ServiceName = "SunshineService";

        public static string ConfigPath()
        {
            string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Sunshine", "config", "sunshine.conf");
            return File.Exists(path) ? path : null;
        }

        public static bool HasCommand()
        {
            string path = ConfigPath();
            return path != null && ReadCommands(File.ReadAllLines(path), out _).Any(IsOurs);
        }

        /// <summary>Adds our command for <paramref name="watcherExe"/>, or removes it when null. Returns true if the file changed.</summary>
        public static bool SetCommand(string watcherExe)
        {
            string path = ConfigPath();
            if (path == null)
            {
                if (watcherExe != null) throw new FileNotFoundException("Sunshine's config (sunshine.conf) was not found.");
                return false;
            }

            string[] lines = File.ReadAllLines(path);
            List<Dictionary<string, object>> commands = ReadCommands(lines, out int lineIndex);
            var others = commands.Where(c => !IsOurs(c)).ToList();
            var updated = new List<Dictionary<string, object>>(others);
            if (watcherExe != null)
            {
                updated.Add(new Dictionary<string, object>
                {
                    // "start" returns right away, so Sunshine doesn't wait for the watcher to exit.
                    ["do"] = $"cmd /c start \"\" \"{watcherExe}\" --background",
                    ["undo"] = "",
                    ["elevated"] = false,
                });
            }

            var serializer = new JavaScriptSerializer();
            if (serializer.Serialize(updated) == serializer.Serialize(commands)) return false;

            var output = lines.ToList();
            string newLine = updated.Count > 0 ? $"{Key} = {serializer.Serialize(updated)}" : null;
            if (lineIndex >= 0)
            {
                if (newLine != null) output[lineIndex] = newLine;
                else output.RemoveAt(lineIndex);
            }
            else if (newLine != null)
            {
                output.Add(newLine);
            }

            string backup = path + ".controllerunlock.bak";
            if (!File.Exists(backup)) File.Copy(path, backup);
            File.WriteAllLines(path, output, new UTF8Encoding(false));
            return true;
        }

        public static bool ServiceRunning()
        {
            try
            {
                using (var sc = new ServiceController(ServiceName))
                    return sc.Status == ServiceControllerStatus.Running;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static void RestartService()
        {
            using (var sc = new ServiceController(ServiceName))
            {
                if (sc.Status != ServiceControllerStatus.Stopped)
                {
                    sc.Stop();
                    sc.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(30));
                }
                sc.Start();
                sc.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(30));
            }
        }

        private static bool IsOurs(Dictionary<string, object> c) =>
            c.TryGetValue("do", out object d) && d is string s && s.IndexOf(Marker, StringComparison.OrdinalIgnoreCase) >= 0;

        private static List<Dictionary<string, object>> ReadCommands(string[] lines, out int lineIndex)
        {
            lineIndex = -1;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimStart();
                if (!line.StartsWith(Key, StringComparison.Ordinal)) continue;
                string rest = line.Substring(Key.Length).TrimStart();
                if (!rest.StartsWith("=", StringComparison.Ordinal)) continue;
                lineIndex = i;
                string value = rest.Substring(1).Trim();
                if (value.Length == 0) return new List<Dictionary<string, object>>();
                var parsed = new JavaScriptSerializer().DeserializeObject(value) as object[]
                             ?? throw new InvalidDataException($"{Key} in sunshine.conf is not a list; not changing it.");
                if (parsed.Any(o => !(o is Dictionary<string, object>)))
                    throw new InvalidDataException($"{Key} in sunshine.conf has entries this app doesn't understand; not changing it.");
                return parsed.Cast<Dictionary<string, object>>().ToList();
            }
            return new List<Dictionary<string, object>>();
        }
    }
}

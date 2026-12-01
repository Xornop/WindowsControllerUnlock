using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ControllerUnlock
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // One watcher per user session; starting it again (Start menu, Sunshine, sign-in) is harmless.
            using (var mutex = new Mutex(true, @"Local\ControllerUnlockWatcher", out bool first))
            {
                if (!first) return;
                bool background = Array.IndexOf(args, "--background") >= 0;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new Watcher(showStartBalloon: !background));
                GC.KeepAlive(mutex);
            }
        }
    }

    /// <summary>
    /// Tray app. After the credential provider unlocked the PC with the combo (it writes
    /// unlocked.flag), lock the PC again once no controller has been connected for the
    /// configured number of seconds, e.g. when the stream ends.
    /// </summary>
    internal sealed class Watcher : ApplicationContext
    {
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool LockWorkStation();

        [DllImport("kernel32.dll")]
        private static extern ulong GetTickCount64();

        private readonly NotifyIcon _icon;
        private readonly System.Windows.Forms.Timer _timer = new System.Windows.Forms.Timer { Interval = 500 };
        private readonly string _logPath;
        private readonly long _bootUnix;

        private AppSettings _settings = Config.LoadSettings();
        private DateTime _settingsReadAt = DateTime.UtcNow;
        private long _handled;          // timestamp of the last flag that was dealt with
        private DateTime? _noPadSince;
        private string _lastTip = "";

        public Watcher(bool showStartBalloon)
        {
            string logDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ControllerUnlock");
            Directory.CreateDirectory(logDir);
            _logPath = Path.Combine(logDir, "watcher.log");
            _bootUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - (long)(GetTickCount64() / 1000);

            var menu = new ContextMenuStrip();
            menu.Items.Add(new ToolStripMenuItem("Controller Unlock: auto-lock") { Enabled = false });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Open settings", null, (s, e) => OpenSettings());
            menu.Items.Add("Exit", null, (s, e) => ExitThread());

            _icon = new NotifyIcon
            {
                Icon = SystemIcons.Shield,
                Text = "Controller Unlock",
                ContextMenuStrip = menu,
                Visible = true,
            };
            _icon.DoubleClick += (s, e) => OpenSettings();

            Log("watcher started");
            if (showStartBalloon)
                _icon.ShowBalloonTip(5000, "Controller Unlock is running",
                    "After an unlock with your controller combo, the PC locks again when the controller disconnects.", ToolTipIcon.Info);

            _timer.Tick += (s, e) => Tick();
            _timer.Start();
        }

        private void Tick()
        {
            try
            {
                if ((DateTime.UtcNow - _settingsReadAt).TotalSeconds >= 5)
                {
                    _settings = Config.LoadSettings();
                    _settingsReadAt = DateTime.UtcNow;
                }

                long set = ReadFlag();
                if (set <= _handled)
                {
                    _noPadSince = null;
                    SetTip("Controller Unlock: waiting for an unlock with the combo");
                    return;
                }

                long age = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - set;
                if (set < _bootUnix - 60)
                {
                    // Written before the last restart: not about this session.
                    Handled(set, "flag from before the last restart ignored");
                }
                else if (age > 20 && Process.GetProcessesByName("LogonUI").Length > 0)
                {
                    // Locked by hand since the combo unlock: leave it alone.
                    Handled(set, "locked manually, flag ignored");
                }
                else if (XInput.Buttons() >= 0)
                {
                    _noPadSince = null;
                    SetTip("Controller Unlock: controller connected");
                }
                else if (_noPadSince == null)
                {
                    _noPadSince = DateTime.UtcNow;
                }
                else
                {
                    double waited = (DateTime.UtcNow - _noPadSince.Value).TotalSeconds;
                    int delay = _settings.AutoLockDelaySeconds;
                    if (waited >= delay)
                    {
                        Handled(set, "controller gone -> locking");
                        LockWorkStation();
                    }
                    else
                    {
                        SetTip($"Controller Unlock: no controller, locking in {Math.Ceiling(delay - waited).ToString(CultureInfo.InvariantCulture)} s");
                    }
                }
            }
            catch (Exception ex)
            {
                Log("error: " + ex.Message);
            }
        }

        private void Handled(long flag, string message)
        {
            _handled = flag;
            _noPadSince = null;
            Log(message);
        }

        /// <summary>Unix time written by the credential provider, or 0 when there is no flag.</summary>
        private static long ReadFlag()
        {
            try
            {
                if (!File.Exists(Config.FlagPath)) return 0;
                return long.TryParse(File.ReadAllText(Config.FlagPath).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long v) ? v : 0;
            }
            catch (IOException)
            {
                return 0;   // being written right now; try again next tick
            }
            catch (UnauthorizedAccessException)
            {
                return 0;
            }
        }

        private void SetTip(string text)
        {
            if (text == _lastTip) return;
            _lastTip = text;
            _icon.Text = text.Length > 63 ? text.Substring(0, 63) : text;   // NotifyIcon limit
        }

        private void OpenSettings()
        {
            string exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ControllerUnlockSettings.exe");
            try
            {
                // UseShellExecute so Windows shows the administrator prompt the Settings app needs.
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Log("could not open settings: " + ex.Message);
            }
        }

        private void Log(string message)
        {
            try
            {
                var info = new FileInfo(_logPath);
                if (info.Exists && info.Length > 1_000_000) info.Delete();
                File.AppendAllText(_logPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {message}\r\n");
            }
            catch (Exception)
            {
                // logging must never stop the watcher
            }
        }

        protected override void ExitThreadCore()
        {
            _timer.Stop();
            _icon.Visible = false;
            _icon.Dispose();
            Log("watcher stopped");
            base.ExitThreadCore();
        }
    }
}

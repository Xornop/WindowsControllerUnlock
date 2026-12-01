using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ControllerUnlock.Settings
{
    internal sealed class MainForm : Form
    {
        private enum RecordStep { Idle, First, Confirm }

        // Status
        private readonly Label _providerStatus = new Label { AutoSize = true };
        private readonly Label _watcherStatus = new Label { AutoSize = true };
        private readonly Button _startWatcher = new Button { Text = "Start", AutoSize = true };
        private readonly Button _stopWatcher = new Button { Text = "Stop", AutoSize = true };
        private readonly Label _controllerStatus = new Label { AutoSize = true };

        // Account
        private readonly TextBox _domain = new TextBox { Width = 260 };
        private readonly TextBox _user = new TextBox { Width = 260 };
        private readonly TextBox _password = new TextBox { Width = 260, UseSystemPasswordChar = true };
        private readonly TextBox _confirm = new TextBox { Width = 260, UseSystemPasswordChar = true };
        private readonly Label _passwordHint = Hint("");

        // Combo
        private readonly Label _comboCurrent = new Label { AutoSize = true };
        private readonly CheckBox _showCombo = new CheckBox { Text = "Show buttons", AutoSize = true };
        private readonly NumericUpDown _comboLength = new NumericUpDown { Minimum = Store.MinComboLength, Maximum = 16, Value = 8, Width = 60 };
        private readonly Button _record = new Button { Text = "Record new combo", AutoSize = true };
        private readonly Button _cancelRecord = new Button { Text = "Cancel", AutoSize = true, Visible = false };
        private readonly Label _recordStatus = new Label { AutoSize = true, MaximumSize = new Size(420, 0) };

        // Auto-lock
        private readonly RadioButton _modeClick = new RadioButton { Text = "Click to launch (default): start Controller Unlock from the Start menu when you want it", AutoSize = true, MaximumSize = new Size(440, 0) };
        private readonly RadioButton _modeBoot = new RadioButton { Text = "Start at sign-in", AutoSize = true };
        private readonly RadioButton _modeSunshine = new RadioButton { Text = "Start when a Sunshine stream starts", AutoSize = true };
        private readonly Label _sunshineHint = Hint("");
        private readonly NumericUpDown _delay = new NumericUpDown { Minimum = Config.MinDelay, Maximum = Config.MaxDelay, Value = 10, Width = 60 };
        private int _pollCount;

        // Bottom
        private readonly Button _save = new Button { Text = "Save", AutoSize = true };
        private readonly Button _close = new Button { Text = "Close", AutoSize = true };
        private readonly Button _forget = new Button { Text = "Remove stored password", AutoSize = true };
        private readonly Label _saveStatus = new Label { AutoSize = true };

        private readonly Timer _poll = new Timer { Interval = 15 };

        private Credentials _stored;
        private List<int> _newCombo;
        private bool _credentialsDirty;
        private bool _settingsDirty;
        private bool _loading;

        private RecordStep _step = RecordStep.Idle;
        private readonly List<int> _first = new List<int>();
        private readonly List<int> _second = new List<int>();
        private int _prevMask;
        private bool _waitForRelease;
        private int _lastShownMask = int.MinValue;

        public MainForm()
        {
            Text = "Controller Unlock Settings";
            Font = SystemFonts.MessageBoxFont;
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;

            var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Padding = new Padding(12) };
            root.Controls.Add(StatusGroup());
            root.Controls.Add(AccountGroup());
            root.Controls.Add(ComboGroup());
            root.Controls.Add(AutoLockGroup());
            root.Controls.Add(Buttons());
            Controls.Add(root);

            AcceptButton = _save;
            CancelButton = _close;

            _domain.TextChanged += (s, e) => MarkCredentialsDirty();
            _user.TextChanged += (s, e) => MarkCredentialsDirty();
            _password.TextChanged += (s, e) => MarkCredentialsDirty();
            _confirm.TextChanged += (s, e) => MarkCredentialsDirty();
            _showCombo.CheckedChanged += (s, e) => ShowCombo();
            _record.Click += (s, e) => StartRecording();
            _cancelRecord.Click += (s, e) => StopRecording("Recording cancelled.");
            foreach (RadioButton r in new[] { _modeClick, _modeBoot, _modeSunshine })
                r.CheckedChanged += (s, e) => { if (((RadioButton)s).Checked) MarkSettingsDirty(); };
            _startWatcher.Click += (s, e) => RunWatcherAction(Store.StartWatcher);
            _stopWatcher.Click += (s, e) => RunWatcherAction(Store.StopWatcher);
            _delay.ValueChanged += (s, e) => MarkSettingsDirty();
            _save.Click += (s, e) => Save();
            _close.Click += (s, e) => Close();
            _forget.Click += (s, e) => Forget();
            _poll.Tick += (s, e) => Poll();

            Load += (s, e) => { LoadAll(); _poll.Start(); };
        }

        // ------------------------------------------------------------------ layout

        private static Label Hint(string text) =>
            new Label { Text = text, AutoSize = true, ForeColor = SystemColors.GrayText, MaximumSize = new Size(440, 0), Margin = new Padding(3, 0, 3, 6) };

        private static GroupBox Group(string title, Control content)
        {
            var g = new GroupBox { Text = title, AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(8), Margin = new Padding(0, 0, 0, 10) };
            content.Dock = DockStyle.Fill;
            g.Controls.Add(content);
            return g;
        }

        private static TableLayoutPanel Grid() => new TableLayoutPanel { ColumnCount = 2, AutoSize = true };

        private static void Row(TableLayoutPanel t, string label, Control c)
        {
            t.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) });
            t.Controls.Add(c);
        }

        private static void Span(TableLayoutPanel t, Control c)
        {
            t.Controls.Add(c);
            t.SetColumnSpan(c, 2);
        }

        private Control StatusGroup()
        {
            var t = Grid();
            Row(t, "Lock screen tile:", _providerStatus);
            var watcher = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            _watcherStatus.Margin = new Padding(3, 6, 6, 3);
            watcher.Controls.Add(_watcherStatus);
            watcher.Controls.Add(_startWatcher);
            watcher.Controls.Add(_stopWatcher);
            Row(t, "Auto-lock:", watcher);
            Row(t, "Controller:", _controllerStatus);
            return Group("Status", t);
        }

        private Control AccountGroup()
        {
            var t = Grid();
            Row(t, "Domain:", _domain);
            Row(t, "Username:", _user);
            Row(t, "Password:", _password);
            Row(t, "Confirm password:", _confirm);
            Span(t, _passwordHint);
            return Group("Windows account", t);
        }

        private Control ComboGroup()
        {
            var t = Grid();
            var current = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            current.Controls.Add(_comboCurrent);
            current.Controls.Add(_showCombo);
            Row(t, "Current combo:", current);
            Row(t, "Number of buttons:", _comboLength);
            var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            buttons.Controls.Add(_record);
            buttons.Controls.Add(_cancelRecord);
            Span(t, buttons);
            Span(t, _recordStatus);
            Span(t, Hint("Press one button at a time (D-pad, A/B/X/Y, LB/RB, Start/Back). On the lock screen, " +
                         "enter the whole combo within 10 seconds. Use at least 8 buttons: there is no limit on attempts."));
            return Group("Button combo", t);
        }

        private Control AutoLockGroup()
        {
            var t = Grid();
            Span(t, Hint("After an unlock with the combo, Controller Unlock (a tray icon) locks the PC again " +
                         "once no controller has been connected for a while, e.g. when your stream ends."));
            Span(t, _modeClick);
            Span(t, _modeBoot);
            Span(t, _modeSunshine);
            Span(t, _sunshineHint);
            var delay = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
            delay.Controls.Add(_delay);
            delay.Controls.Add(new Label { Text = "seconds without a controller", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
            Row(t, "Lock after:", delay);
            return Group("Auto-lock", t);
        }

        private Control Buttons()
        {
            var t = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var left = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
            left.Controls.Add(_forget);
            var right = new FlowLayoutPanel { AutoSize = true, Margin = Padding.Empty };
            right.Controls.Add(_save);
            right.Controls.Add(_close);
            t.Controls.Add(left, 0, 0);
            t.Controls.Add(right, 1, 0);
            t.Controls.Add(_saveStatus, 0, 1);
            t.SetColumnSpan(_saveStatus, 2);
            return t;
        }

        // ------------------------------------------------------------------ load

        private void LoadAll()
        {
            _loading = true;
            try
            {
                bool provider = Store.ProviderRegistered();
                _providerStatus.Text = provider ? "Installed" : "Not installed (run the installer again)";
                _providerStatus.ForeColor = provider ? SystemColors.ControlText : Color.Firebrick;
                UpdateWatcherStatus();

                try
                {
                    _stored = Store.LoadCredentials();
                }
                catch (Exception ex)
                {
                    _stored = null;
                    MessageBox.Show(this, "The stored settings could not be read and will be replaced when you save.\n\n" + ex.Message,
                        Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }

                _domain.Text = _stored?.Domain ?? Environment.MachineName;
                _user.Text = _stored?.User ?? Environment.UserName;
                _password.Text = _confirm.Text = "";
                _passwordHint.Text = _stored == null
                    ? "Use your Windows password. For a Microsoft account, that's the account password, not your PIN."
                    : "Leave empty to keep the current password. For a Microsoft account, use the account password, not your PIN.";
                _newCombo = null;
                if (_stored != null) _comboLength.Value = Math.Max(_comboLength.Minimum, Math.Min(_comboLength.Maximum, _stored.Combo.Count));
                ShowCombo();
                _forget.Enabled = _stored != null;

                AppSettings settings = Config.LoadSettings();
                _modeClick.Checked = settings.StartMode == StartMode.Click;
                _modeBoot.Checked = settings.StartMode == StartMode.Boot;
                _modeSunshine.Checked = settings.StartMode == StartMode.Sunshine;
                _delay.Value = settings.AutoLockDelaySeconds;

                bool sunshine = Sunshine.ConfigPath() != null;
                _modeSunshine.Enabled = sunshine || settings.StartMode == StartMode.Sunshine;
                _sunshineHint.Text = sunshine
                    ? "Adds a command to Sunshine's settings that starts Controller Unlock with each stream."
                    : "Sunshine was not found (C:\\Program Files\\Sunshine).";

                _credentialsDirty = _settingsDirty = false;
            }
            finally
            {
                _loading = false;
            }
        }

        private void ShowCombo()
        {
            List<int> combo = _newCombo ?? _stored?.Combo;
            if (combo == null || combo.Count == 0)
            {
                _comboCurrent.Text = "Not set";
                _showCombo.Visible = false;
                return;
            }
            _showCombo.Visible = true;
            string prefix = _newCombo != null ? "New, not saved yet: " : "";
            _comboCurrent.Text = prefix + (_showCombo.Checked
                ? string.Join(", ", combo.Select(XInput.Describe))
                : $"{combo.Count} buttons");
        }

        private void MarkCredentialsDirty()
        {
            if (_loading) return;
            _credentialsDirty = true;
            _saveStatus.Text = "";
        }

        private void MarkSettingsDirty()
        {
            if (_loading) return;
            _settingsDirty = true;
            _saveStatus.Text = "";
        }

        // ------------------------------------------------------------------ controller + recording

        private void UpdateWatcherStatus()
        {
            bool running = Store.WatcherRunning();
            _watcherStatus.Text = running ? "Running" : "Not running";
            _startWatcher.Enabled = !running;
            _stopWatcher.Enabled = running;
        }

        private void RunWatcherAction(Action action)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                Error(ex.Message);
            }
        }

        private void Poll()
        {
            if (++_pollCount % 60 == 0) UpdateWatcherStatus();
            int mask = XInput.Buttons();

            if (mask != _lastShownMask)
            {
                _lastShownMask = mask;
                _controllerStatus.Text = mask < 0 ? "Not connected (connect a controller or start a stream)"
                    : mask == 0 ? "Connected"
                    : "Connected, pressing " + XInput.Describe(mask);
                _controllerStatus.ForeColor = mask < 0 ? Color.Firebrick : SystemColors.ControlText;
            }

            if (_step == RecordStep.Idle) return;
            if (mask < 0)
            {
                StopRecording("The controller disconnected. Recording stopped.");
                return;
            }

            if (_waitForRelease)
            {
                // Between the first entry and the confirmation, wait until all buttons are released.
                if (mask == 0) _waitForRelease = false;
                _prevMask = mask;
                return;
            }

            if (_prevMask == 0 && mask != 0)
            {
                List<int> target = _step == RecordStep.First ? _first : _second;
                target.Add(mask);
                int n = (int)_comboLength.Value;
                if (target.Count < n)
                {
                    _recordStatus.Text = (_step == RecordStep.First ? "Recording: " : "Confirming: ") + $"button {target.Count} of {n} recorded.";
                }
                else if (_step == RecordStep.First)
                {
                    _step = RecordStep.Confirm;
                    _waitForRelease = true;
                    _recordStatus.Text = $"Now press the same {n} buttons again to confirm.";
                }
                else if (_first.SequenceEqual(_second))
                {
                    _newCombo = new List<int>(_first);
                    StopRecording("New combo recorded. Click Save to use it.");
                    MarkCredentialsDirty();
                    ShowCombo();
                }
                else
                {
                    _first.Clear();
                    _second.Clear();
                    _step = RecordStep.First;
                    _waitForRelease = true;
                    _recordStatus.Text = $"The two entries didn't match. Start again: press {n} buttons.";
                }
            }
            _prevMask = mask;
        }

        private void StartRecording()
        {
            if (XInput.Buttons() < 0)
            {
                _recordStatus.Text = "No controller found. Connect a controller (or start a stream), then try again.";
                return;
            }
            _first.Clear();
            _second.Clear();
            _step = RecordStep.First;
            _waitForRelease = true;
            _prevMask = 0;
            _record.Enabled = false;
            _comboLength.Enabled = false;
            _cancelRecord.Visible = true;
            _recordStatus.Text = $"Press {(int)_comboLength.Value} buttons, one at a time.";
        }

        private void StopRecording(string message)
        {
            _step = RecordStep.Idle;
            _first.Clear();
            _second.Clear();
            _record.Enabled = true;
            _comboLength.Enabled = true;
            _cancelRecord.Visible = false;
            _recordStatus.Text = message;
        }

        // ------------------------------------------------------------------ save / forget

        private bool Save()
        {
            if (_step != RecordStep.Idle)
            {
                Error("Finish or cancel recording the combo first.");
                return false;
            }

            Credentials toSave = null;
            if (_credentialsDirty)
            {
                string domain = _domain.Text.Trim(), user = _user.Text.Trim();
                if (domain.Length == 0 || user.Length == 0) return Error("Enter the domain and the username.");

                string password;
                if (_password.Text.Length > 0 || _confirm.Text.Length > 0)
                {
                    if (_password.Text != _confirm.Text) return Error("The passwords don't match.");
                    password = _password.Text;
                }
                else if (_stored != null)
                {
                    password = _stored.Password;
                }
                else
                {
                    return Error("Enter your Windows password.");
                }

                List<int> combo = _newCombo ?? _stored?.Combo;
                if (combo == null || combo.Count < Store.MinComboLength) return Error("Record a button combo first.");

                toSave = new Credentials { Domain = domain, User = user, Password = password, Combo = combo };
            }

            try
            {
                if (toSave != null) Store.SaveCredentials(toSave);
                if (_settingsDirty)
                {
                    var mode = _modeBoot.Checked ? StartMode.Boot : _modeSunshine.Checked ? StartMode.Sunshine : StartMode.Click;
                    bool sunshineChanged = Store.SaveSettings(new AppSettings { StartMode = mode, AutoLockDelaySeconds = (int)_delay.Value });
                    if (sunshineChanged && Sunshine.ServiceRunning() &&
                        MessageBox.Show(this, "Sunshine's settings were changed. Restart Sunshine now so the change takes effect?\n\nA stream that is running now will be disconnected.",
                            Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                    {
                        Sunshine.RestartService();
                    }
                }
            }
            catch (Exception ex)
            {
                return Error("Saving failed: " + ex.Message);
            }

            LoadAll();
            _recordStatus.Text = "";
            _saveStatus.ForeColor = SystemColors.ControlText;
            _saveStatus.Text = "Saved.";
            return true;
        }

        private void Forget()
        {
            if (MessageBox.Show(this, "Remove the stored password and combo? You won't be able to unlock with the controller until you set them again.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            try
            {
                Store.DeleteCredentials();
            }
            catch (Exception ex)
            {
                Error("Removing failed: " + ex.Message);
                return;
            }
            LoadAll();
            _saveStatus.ForeColor = SystemColors.ControlText;
            _saveStatus.Text = "Stored password and combo removed.";
        }

        private bool Error(string message)
        {
            _saveStatus.ForeColor = Color.Firebrick;
            _saveStatus.Text = message;
            return false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if ((_credentialsDirty || _settingsDirty) && e.CloseReason == CloseReason.UserClosing)
            {
                DialogResult answer = MessageBox.Show(this, "Save your changes?", Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (answer == DialogResult.Cancel || (answer == DialogResult.Yes && !Save()))
                {
                    e.Cancel = true;
                    return;
                }
            }
            _poll.Stop();
            base.OnFormClosing(e);
        }
    }
}

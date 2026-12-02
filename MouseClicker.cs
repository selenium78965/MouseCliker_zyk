using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Reflection.AssemblyTitle("鼠标连点器")]
[assembly: System.Reflection.AssemblyDescription("简易鼠标连点器：可调点击速度，支持全局快捷键开关")]
[assembly: System.Reflection.AssemblyProduct("MouseClicker")]
[assembly: System.Reflection.AssemblyVersion("1.0.0.0")]
[assembly: System.Reflection.AssemblyFileVersion("1.0.0.0")]

namespace MouseClicker
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            try { Native.SetProcessDPIAware(); }
            catch { }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            bool createdNew;
            using (Mutex mutex = new Mutex(true, "MouseClicker.SingleInstance", out createdNew))
            {
                if (!createdNew)
                {
                    MessageBox.Show("鼠标连点器已经在运行了。", "鼠标连点器",
                        MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.Run(new MainForm());
            }
        }
    }

    internal static class Native
    {
        public const uint INPUT_MOUSE = 0;

        public const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
        public const uint MOUSEEVENTF_LEFTUP = 0x0004;
        public const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
        public const uint MOUSEEVENTF_RIGHTUP = 0x0010;
        public const uint MOUSEEVENTF_MIDDLEDOWN = 0x0020;
        public const uint MOUSEEVENTF_MIDDLEUP = 0x0040;

        public const uint MOD_ALT = 0x0001;
        public const uint MOD_CONTROL = 0x0002;
        public const uint MOD_SHIFT = 0x0004;
        public const uint MOD_WIN = 0x0008;
        public const uint MOD_NOREPEAT = 0x4000;

        [StructLayout(LayoutKind.Sequential)]
        public struct MOUSEINPUT
        {
            public int dx;
            public int dy;
            public uint mouseData;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct HARDWAREINPUT
        {
            public uint uMsg;
            public ushort wParamL;
            public ushort wParamH;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION
        {
            [FieldOffset(0)] public MOUSEINPUT mi;
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public HARDWAREINPUT hi;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

        [DllImport("winmm.dll", EntryPoint = "timeBeginPeriod")]
        public static extern uint TimeBeginPeriod(uint uPeriod);

        [DllImport("winmm.dll", EntryPoint = "timeEndPeriod")]
        public static extern uint TimeEndPeriod(uint uPeriod);
    }

    /// <summary>后台线程按固定间隔发送鼠标点击，不受界面线程影响。</summary>
    internal sealed class AutoClicker
    {
        private readonly ManualResetEvent _stopEvent = new ManualResetEvent(false);
        private Thread _thread;
        private volatile bool _running;
        private long _clicks;
        private int _intervalMs = 100;
        private uint _downFlag = Native.MOUSEEVENTF_LEFTDOWN;
        private uint _upFlag = Native.MOUSEEVENTF_LEFTUP;

        public bool IsRunning { get { return _running; } }

        public long Clicks { get { return Interlocked.Read(ref _clicks); } }

        public void Start(int intervalMs, MouseButtons button)
        {
            if (_running) return;
            if (intervalMs < 1) intervalMs = 1;

            _intervalMs = intervalMs;
            switch (button)
            {
                case MouseButtons.Right:
                    _downFlag = Native.MOUSEEVENTF_RIGHTDOWN;
                    _upFlag = Native.MOUSEEVENTF_RIGHTUP;
                    break;
                case MouseButtons.Middle:
                    _downFlag = Native.MOUSEEVENTF_MIDDLEDOWN;
                    _upFlag = Native.MOUSEEVENTF_MIDDLEUP;
                    break;
                default:
                    _downFlag = Native.MOUSEEVENTF_LEFTDOWN;
                    _upFlag = Native.MOUSEEVENTF_LEFTUP;
                    break;
            }

            Interlocked.Exchange(ref _clicks, 0);
            _stopEvent.Reset();
            _running = true;
            _thread = new Thread(Loop);
            _thread.IsBackground = true;
            _thread.Name = "MouseClicker";
            _thread.Start();
        }

        public void Stop()
        {
            _running = false;
            _stopEvent.Set();
            Thread t = _thread;
            if (t != null) t.Join(1500);
            _thread = null;
        }

        private void Loop()
        {
            Native.TimeBeginPeriod(1);
            try
            {
                int size = Marshal.SizeOf(typeof(Native.INPUT));
                Native.INPUT[] buffer = new Native.INPUT[2];
                buffer[0].type = Native.INPUT_MOUSE;
                buffer[1].type = Native.INPUT_MOUSE;

                Stopwatch sw = Stopwatch.StartNew();
                long nextTick = 0;

                while (_running)
                {
                    buffer[0].u.mi.dwFlags = _downFlag;
                    buffer[1].u.mi.dwFlags = _upFlag;
                    if (Native.SendInput(2, buffer, size) == 2)
                    {
                        Interlocked.Increment(ref _clicks);
                    }

                    nextTick += _intervalMs;
                    long now = sw.ElapsedMilliseconds;
                    int wait = (int)(nextTick - now);
                    if (wait < 0)
                    {
                        // 落后太多（例如被系统卡住）就重新对齐节奏，避免突然连发补点
                        if (wait < -250) nextTick = now;
                        wait = 0;
                    }
                    if (_stopEvent.WaitOne(wait)) break;
                }
            }
            finally
            {
                Native.TimeEndPeriod(1);
            }
        }
    }

    internal sealed class MainForm : Form
    {
        private const int HotkeyId = 0x4D43;

        private static readonly Color PageBack = Color.FromArgb(247, 248, 250);
        private static readonly Color Accent = Color.FromArgb(37, 99, 235);
        private static readonly Color AccentHover = Color.FromArgb(59, 130, 246);
        private static readonly Color AccentDown = Color.FromArgb(29, 78, 216);
        private static readonly Color MutedText = Color.FromArgb(107, 114, 128);
        private static readonly Color RunningBack = Color.FromArgb(229, 234, 241);
        private static readonly Color RunningText = Color.FromArgb(71, 85, 105);

        private readonly AutoClicker _clicker = new AutoClicker();
        private readonly System.Windows.Forms.Timer _uiTimer = new System.Windows.Forms.Timer();
        private readonly float _scale = 1f;

        private NumericUpDown _numInterval;
        private ComboBox _cmbButton;
        private Button _btnHotkey;
        private Button _btnToggle;
        private Label _lblRate;
        private Label _lblStatus;
        private Label _lblCount;
        private Label _lblHotkeyTip;

        private uint _hotkeyMods;
        private uint _hotkeyVk = (uint)Keys.F6;
        private bool _hotkeyRegistered;
        private bool _recording;
        private string _hotkeyHint = "点击按钮可更换快捷键";

        public MainForm()
        {
            SuspendLayout();

            // 按屏幕缩放比例手动排布，避免 WinForms 自动缩放把布局拉乱
            using (Graphics graphics = Graphics.FromHwnd(IntPtr.Zero))
            {
                _scale = graphics.DpiX / 96f;
            }
            if (_scale < 1f) _scale = 1f;

            Text = "鼠标连点器";
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleMode = AutoScaleMode.None;
            ClientSize = Sz(420, 326);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            BackColor = PageBack;
            KeyPreview = true;
            try { Icon = System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath); }
            catch { }

            BuildUi();

            ResumeLayout(false);
            PerformLayout();

            Load += OnFormLoad;
            FormClosing += OnFormClosing;
            KeyDown += OnFormKeyDown;

            _uiTimer.Interval = 150;
            _uiTimer.Tick += OnUiTick;
        }

        // ---------------- 界面 ----------------

        private void BuildUi()
        {
            Label lblInterval = MakeLabel("点击间隔", 20, 20, 72, 21);
            Label lblUnit = MakeLabel("毫秒", 200, 20, 34, 21);
            _lblRate = MakeLabel(string.Empty, 238, 20, 162, 21);
            _lblRate.ForeColor = MutedText;

            _numInterval = new NumericUpDown();
            _numInterval.Location = P(96, 16);
            _numInterval.Size = Sz(96, 27);
            _numInterval.Font = new Font(Font.FontFamily, 10F, FontStyle.Regular, GraphicsUnit.Point);
            _numInterval.Minimum = 1;
            _numInterval.Maximum = 60000;
            _numInterval.Increment = 10;
            _numInterval.Value = 100;
            _numInterval.TextAlign = HorizontalAlignment.Center;
            _numInterval.ValueChanged += delegate { UpdateRateLabel(); };

            Label lblButton = MakeLabel("鼠标按键", 20, 60, 72, 21);
            _cmbButton = new ComboBox();
            _cmbButton.Location = P(96, 56);
            _cmbButton.Size = Sz(96, 26);
            _cmbButton.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbButton.FlatStyle = FlatStyle.System;
            _cmbButton.Items.Add("左键");
            _cmbButton.Items.Add("右键");
            _cmbButton.Items.Add("中键");
            _cmbButton.SelectedIndex = 0;

            Label lblHotkey = MakeLabel("开关快捷键", 20, 100, 72, 21);
            _btnHotkey = new Button();
            _btnHotkey.Location = P(96, 96);
            _btnHotkey.Size = Sz(96, 28);
            _btnHotkey.Text = "F6";
            _btnHotkey.UseVisualStyleBackColor = true;
            _btnHotkey.Click += OnHotkeyButtonClick;
            _btnHotkey.Leave += OnHotkeyButtonLeave;

            _lblHotkeyTip = MakeLabel(string.Empty, 200, 100, 200, 21);
            _lblHotkeyTip.Font = new Font(Font.FontFamily, 8.25F, FontStyle.Regular, GraphicsUnit.Point);
            _lblHotkeyTip.ForeColor = MutedText;

            Panel divider = new Panel();
            divider.Location = P(20, 142);
            divider.Size = Sz(380, 1);
            divider.BackColor = Color.FromArgb(226, 229, 234);

            _btnToggle = new Button();
            _btnToggle.Location = P(20, 160);
            _btnToggle.Size = Sz(380, 52);
            _btnToggle.Text = "开始连点（F6）";
            _btnToggle.Font = new Font(Font.FontFamily, 12F, FontStyle.Bold, GraphicsUnit.Point);
            _btnToggle.FlatStyle = FlatStyle.Flat;
            _btnToggle.FlatAppearance.BorderSize = 0;
            _btnToggle.FlatAppearance.MouseOverBackColor = AccentHover;
            _btnToggle.FlatAppearance.MouseDownBackColor = AccentDown;
            _btnToggle.UseVisualStyleBackColor = false;
            _btnToggle.BackColor = Accent;
            _btnToggle.ForeColor = Color.White;
            _btnToggle.Cursor = Cursors.Hand;
            _btnToggle.Click += OnToggleButtonClick;

            _lblStatus = new Label();
            _lblStatus.Location = P(20, 226);
            _lblStatus.Size = Sz(210, 24);
            _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblStatus.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold, GraphicsUnit.Point);
            _lblStatus.BackColor = Color.Transparent;

            _lblCount = new Label();
            _lblCount.Location = P(210, 226);
            _lblCount.Size = Sz(190, 24);
            _lblCount.TextAlign = ContentAlignment.MiddleRight;
            _lblCount.ForeColor = MutedText;
            _lblCount.BackColor = Color.Transparent;

            Label lblHint = new Label();
            lblHint.Location = P(20, 262);
            lblHint.Size = Sz(380, 50);
            lblHint.AutoSize = false;
            lblHint.TextAlign = ContentAlignment.TopLeft;
            lblHint.Font = new Font(Font.FontFamily, 8.25F, FontStyle.Regular, GraphicsUnit.Point);
            lblHint.ForeColor = MutedText;
            lblHint.BackColor = Color.Transparent;
            lblHint.Text = "快捷键在任意程序中生效，连点会发送到当前鼠标位置。\r\n"
                         + "要点击管理员权限的窗口时，请右键本程序并以管理员身份运行。";

            Controls.Add(lblInterval);
            Controls.Add(_numInterval);
            Controls.Add(lblUnit);
            Controls.Add(_lblRate);
            Controls.Add(lblButton);
            Controls.Add(_cmbButton);
            Controls.Add(lblHotkey);
            Controls.Add(_btnHotkey);
            Controls.Add(_lblHotkeyTip);
            Controls.Add(divider);
            Controls.Add(_btnToggle);
            Controls.Add(_lblStatus);
            Controls.Add(_lblCount);
            Controls.Add(lblHint);
        }

        private Label MakeLabel(string text, int x, int y, int width, int height)
        {
            Label label = new Label();
            label.Text = text;
            label.Location = P(x, y);
            label.Size = Sz(width, height);
            label.AutoSize = false;
            label.TextAlign = ContentAlignment.MiddleLeft;
            label.BackColor = Color.Transparent;
            return label;
        }

        private Point P(int x, int y)
        {
            return new Point(Scaled(x), Scaled(y));
        }

        private Size Sz(int width, int height)
        {
            return new Size(Scaled(width), Scaled(height));
        }

        private int Scaled(int value)
        {
            return (int)Math.Round(value * _scale);
        }

        // ---------------- 生命周期 ----------------

        private void OnFormLoad(object sender, EventArgs e)
        {
            RegisterDefaultHotkey();
            UpdateRateLabel();
            UpdateHotkeyUi();
            UpdateRunningUi(false);
            _uiTimer.Start();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            _uiTimer.Stop();
            _clicker.Stop();
            UnregisterHotkey();
        }

        private void OnUiTick(object sender, EventArgs e)
        {
            _lblCount.Text = "点击 " + _clicker.Clicks.ToString("N0") + " 次";
        }

        // ---------------- 快捷键 ----------------

        private void RegisterDefaultHotkey()
        {
            _hotkeyMods = 0;
            _hotkeyVk = (uint)Keys.F6;
            if (Native.RegisterHotKey(Handle, HotkeyId, Native.MOD_NOREPEAT, _hotkeyVk))
            {
                _hotkeyRegistered = true;
                return;
            }

            for (int vk = (int)Keys.F7; vk <= (int)Keys.F12; vk++)
            {
                if (Native.RegisterHotKey(Handle, HotkeyId, Native.MOD_NOREPEAT, (uint)vk))
                {
                    _hotkeyVk = (uint)vk;
                    _hotkeyRegistered = true;
                    _hotkeyHint = "F6 已被占用，已改用 " + HotkeyText;
                    return;
                }
            }

            _hotkeyRegistered = false;
            _hotkeyHint = "全局快捷键不可用";
            MessageBox.Show(this,
                "F6–F12 都被其他程序占用了，无法注册全局快捷键。\r\n"
                + "你仍然可以用界面上的大按钮开始和停止。",
                "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void OnHotkeyButtonClick(object sender, EventArgs e)
        {
            if (_recording)
            {
                CancelRecording();
                return;
            }
            if (_clicker.IsRunning) return;

            // 先注销当前快捷键，否则按到相同按键会被系统直接吞掉，窗口收不到 KeyDown
            _recording = true;
            UnregisterHotkey();
            _hotkeyHint = "请按下新的快捷键（Esc 取消）";
            UpdateHotkeyUi();
            _btnHotkey.Focus();
        }

        private void OnHotkeyButtonLeave(object sender, EventArgs e)
        {
            if (_recording) CancelRecording();
        }

        private void OnFormKeyDown(object sender, KeyEventArgs e)
        {
            if (!_recording) return;
            e.Handled = true;
            e.SuppressKeyPress = true;

            if (e.KeyCode == Keys.Escape)
            {
                CancelRecording();
                return;
            }
            // 只按下修饰键时继续等待主键
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu
                || e.KeyCode == Keys.LWin || e.KeyCode == Keys.RWin)
            {
                return;
            }

            uint mods = 0;
            if (e.Control) mods |= Native.MOD_CONTROL;
            if (e.Alt) mods |= Native.MOD_ALT;
            if (e.Shift) mods |= Native.MOD_SHIFT;

            int code = (int)e.KeyCode;
            bool isFunctionKey = code >= (int)Keys.F1 && code <= (int)Keys.F12;
            bool isLetterOrDigit =
                (code >= (int)Keys.A && code <= (int)Keys.Z) ||
                (code >= (int)Keys.D0 && code <= (int)Keys.D9);

            if (!isFunctionKey && !(isLetterOrDigit && mods != 0))
            {
                _hotkeyHint = "单键请用 F1–F12；字母/数字请配合 Ctrl、Alt、Shift";
                UpdateHotkeyUi();
                return;
            }

            _recording = false;
            ApplyHotkey(mods, (uint)code);
        }

        private void CancelRecording()
        {
            _recording = false;
            if (!_hotkeyRegistered)
            {
                _hotkeyRegistered = Native.RegisterHotKey(Handle, HotkeyId,
                    _hotkeyMods | Native.MOD_NOREPEAT, _hotkeyVk);
            }
            _hotkeyHint = "点击按钮可更换快捷键";
            UpdateHotkeyUi();
        }

        private void ApplyHotkey(uint mods, uint vk)
        {
            uint oldMods = _hotkeyMods;
            uint oldVk = _hotkeyVk;

            UnregisterHotkey();
            if (Native.RegisterHotKey(Handle, HotkeyId, mods | Native.MOD_NOREPEAT, vk))
            {
                _hotkeyMods = mods;
                _hotkeyVk = vk;
                _hotkeyRegistered = true;
                _hotkeyHint = "点击按钮可更换快捷键";
            }
            else
            {
                _hotkeyRegistered = Native.RegisterHotKey(Handle, HotkeyId,
                    oldMods | Native.MOD_NOREPEAT, oldVk);
                MessageBox.Show(this, "这个快捷键被别的程序占用了，请换一个。", "设置失败",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            UpdateHotkeyUi();
            UpdateRunningUi(_clicker.IsRunning);
        }

        private void UnregisterHotkey()
        {
            if (_hotkeyRegistered)
            {
                Native.UnregisterHotKey(Handle, HotkeyId);
                _hotkeyRegistered = false;
            }
        }

        private string HotkeyText
        {
            get
            {
                string text = string.Empty;
                if ((_hotkeyMods & Native.MOD_CONTROL) != 0) text += "Ctrl+";
                if ((_hotkeyMods & Native.MOD_ALT) != 0) text += "Alt+";
                if ((_hotkeyMods & Native.MOD_SHIFT) != 0) text += "Shift+";
                return text + KeyDisplayName(_hotkeyVk);
            }
        }

        private static string KeyDisplayName(uint vk)
        {
            int code = (int)vk;
            if (code >= (int)Keys.F1 && code <= (int)Keys.F12) return "F" + (code - (int)Keys.F1 + 1);
            if (code >= (int)Keys.A && code <= (int)Keys.Z) return ((char)code).ToString();
            if (code >= (int)Keys.D0 && code <= (int)Keys.D9) return ((char)('0' + code - (int)Keys.D0)).ToString();
            return ((Keys)code).ToString();
        }

        private void UpdateHotkeyUi()
        {
            _btnHotkey.Text = _recording ? "按键中…" : HotkeyText;
            _lblHotkeyTip.Text = _hotkeyHint;
            if (!_clicker.IsRunning)
            {
                _btnToggle.Text = "开始连点（" + HotkeyText + "）";
            }
        }

        // ---------------- 开始 / 停止 ----------------

        private void OnToggleButtonClick(object sender, EventArgs e)
        {
            if (_clicker.IsRunning) StopClicking();
            else StartClicking();
        }

        private void StartClicking()
        {
            if (_recording) CancelRecording();
            _clicker.Start((int)_numInterval.Value, SelectedButton());
            UpdateRunningUi(true);
        }

        private void StopClicking()
        {
            _clicker.Stop();
            UpdateRunningUi(false);
        }

        private MouseButtons SelectedButton()
        {
            switch (_cmbButton.SelectedIndex)
            {
                case 1: return MouseButtons.Right;
                case 2: return MouseButtons.Middle;
                default: return MouseButtons.Left;
            }
        }

        private void UpdateRunningUi(bool running)
        {
            _numInterval.Enabled = !running;
            _cmbButton.Enabled = !running;
            _btnHotkey.Enabled = !running;

            if (running)
            {
                if (_hotkeyRegistered)
                {
                    _btnToggle.Text = "连点中…（按 " + HotkeyText + " 停止）";
                    // 禁用按钮：否则连点会点到自己身上，刚点“开始”就被自己点停了
                    _btnToggle.Enabled = false;
                }
                else
                {
                    _btnToggle.Text = "停止连点";
                    _btnToggle.Enabled = true;
                }
                _btnToggle.BackColor = RunningBack;
                _btnToggle.ForeColor = RunningText;
                _btnToggle.Cursor = Cursors.Default;
                Text = "鼠标连点器 - 连点中";
                _lblStatus.Text = "● 连点中";
                _lblStatus.ForeColor = Color.FromArgb(22, 163, 74);
            }
            else
            {
                _btnToggle.Text = "开始连点（" + HotkeyText + "）";
                _btnToggle.Enabled = true;
                _btnToggle.BackColor = Accent;
                _btnToggle.ForeColor = Color.White;
                _btnToggle.Cursor = Cursors.Hand;
                Text = "鼠标连点器";
                _lblStatus.Text = "● 已停止";
                _lblStatus.ForeColor = MutedText;
            }
        }

        private void UpdateRateLabel()
        {
            double perSecond = 1000.0 / (double)_numInterval.Value;
            _lblRate.Text = "≈ " + (perSecond >= 10.0
                ? perSecond.ToString("0")
                : perSecond.ToString("0.0")) + " 次/秒";
        }

        protected override void WndProc(ref Message m)
        {
            const int WM_HOTKEY = 0x0312;
            if (m.Msg == WM_HOTKEY && m.WParam.ToInt32() == HotkeyId)
            {
                if (_clicker.IsRunning) StopClicking();
                else StartClicking();
            }
            base.WndProc(ref m);
        }
    }
}

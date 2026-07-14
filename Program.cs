using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace MouseClicker;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        if (args.Length == 2 && args[0].Equals("--render-preview", StringComparison.OrdinalIgnoreCase))
        {
            using var form = new MainForm
            {
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-10000, -10000)
            };
            form.Show();
            Application.DoEvents();
            using var preview = new Bitmap(form.Width, form.Height);
            form.DrawToBitmap(preview, new Rectangle(Point.Empty, form.Size));
            preview.Save(Path.GetFullPath(args[1]), ImageFormat.Png);
            form.Close();
            return;
        }

        Application.Run(new MainForm());
    }
}

internal sealed class MainForm : Form
{
    private const int HotkeyToggleId = 0x5A01;
    private const int HotkeyCaptureId = 0x5A02;
    private const int HotkeyStopId = 0x5A03;
    private const int WmHotkey = 0x0312;
    private const uint ModNoRepeat = 0x4000;

    private readonly NumericUpDown _intervalInput = new();
    private readonly ComboBox _buttonInput = new();
    private readonly ComboBox _clickTypeInput = new();
    private readonly RadioButton _currentPositionInput = new();
    private readonly RadioButton _fixedPositionInput = new();
    private readonly NumericUpDown _xInput = new();
    private readonly NumericUpDown _yInput = new();
    private readonly CheckBox _restorePositionInput = new();
    private readonly CheckBox _infiniteInput = new();
    private readonly NumericUpDown _countInput = new();
    private readonly ModernButton _startButton = new();
    private readonly ModernButton _stopButton = new();
    private readonly Label _statusLabel = new();
    private readonly Label _counterLabel = new();
    private readonly RoundedLabel _backendLabel = new();
    private readonly ModernButton _floatingTargetButton = new();
    private readonly ToolTip _toolTip = new();
    private readonly InterceptionMouseBackend _interceptionBackend;

    private CancellationTokenSource? _clickCancellation;
    private FloatingTargetForm? _floatingTarget;
    private readonly CancellationTokenSource _emergencyStopCancellation = new();
    private long _completedClicks;
    private bool _hotkeysRegistered;

    public MainForm()
    {
        Text = "鼠标连点器";
        ClientSize = new Size(700, 660);
        MinimumSize = new Size(716, 699);
        MaximumSize = new Size(716, 699);
        StartPosition = FormStartPosition.CenterScreen;
        MaximizeBox = false;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        Font = new Font("Microsoft YaHei UI", 9F);
        BackColor = Color.FromArgb(247, 249, 252);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildModernInterface();
        _interceptionBackend = new InterceptionMouseBackend();
        _interceptionBackend.StatusChanged += (_, _) =>
        {
            if (IsHandleCreated && !IsDisposed)
            {
                BeginInvoke(UpdateBackendLabel);
            }
        };
        UpdateBackendLabel();
        UpdatePositionControls();
        UpdateCountControls();
        SetRunningState(false);
        _ = Task.Run(() => WatchEmergencyStopAsync(_emergencyStopCancellation.Token));
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);

        bool toggle = NativeMethods.RegisterHotKey(Handle, HotkeyToggleId, ModNoRepeat, (uint)Keys.F6);
        bool capture = NativeMethods.RegisterHotKey(Handle, HotkeyCaptureId, ModNoRepeat, (uint)Keys.F7);
        bool stop = NativeMethods.RegisterHotKey(Handle, HotkeyStopId, ModNoRepeat, (uint)Keys.F8);
        _hotkeysRegistered = toggle && capture && stop;

        if (!_hotkeysRegistered)
        {
            NativeMethods.UnregisterHotKey(Handle, HotkeyToggleId);
            NativeMethods.UnregisterHotKey(Handle, HotkeyCaptureId);
            NativeMethods.UnregisterHotKey(Handle, HotkeyStopId);
            BeginInvoke(() => MessageBox.Show(
                this,
                "F6、F7 或 F8 已被其他程序占用。界面按钮仍可使用，关闭占用热键的程序后重启本工具即可恢复全局热键。",
                "热键注册失败",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning));
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (_hotkeysRegistered)
        {
            NativeMethods.UnregisterHotKey(Handle, HotkeyToggleId);
            NativeMethods.UnregisterHotKey(Handle, HotkeyCaptureId);
            NativeMethods.UnregisterHotKey(Handle, HotkeyStopId);
        }

        base.OnHandleDestroyed(e);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        _emergencyStopCancellation.Cancel();
        StopClicking();
        _floatingTarget?.Close();
        _interceptionBackend.Dispose();
        base.OnFormClosing(e);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            switch (m.WParam.ToInt32())
            {
                case HotkeyToggleId:
                    ToggleClicking();
                    return;
                case HotkeyCaptureId:
                    CapturePosition();
                    return;
                case HotkeyStopId:
                    StopClicking();
                    return;
            }
        }

        base.WndProc(ref m);
    }

    private void BuildInterface()
    {
        var title = new Label
        {
            AutoSize = true,
            Text = "鼠标连点器",
            Font = new Font(Font.FontFamily, 19F, FontStyle.Bold),
            ForeColor = Color.FromArgb(28, 39, 58),
            Location = new Point(24, 18)
        };

        var subtitle = new Label
        {
            AutoSize = true,
            Text = "全局热键控制，切回游戏也能随时启停",
            ForeColor = Color.FromArgb(100, 110, 128),
            Location = new Point(27, 58)
        };

        _backendLabel.AutoSize = false;
        _backendLabel.TextAlign = ContentAlignment.MiddleRight;
        _backendLabel.SetBounds(282, 55, 253, 24);
        _backendLabel.Font = new Font(Font.FontFamily, 8.5F, FontStyle.Bold);

        var settingsGroup = CreateGroup("点击设置", new Point(20, 91), new Size(520, 127));
        settingsGroup.Controls.Add(CreateLabel("间隔", 18, 37));
        _intervalInput.SetBounds(72, 32, 116, 30);
        _intervalInput.Minimum = 1;
        _intervalInput.Maximum = 60000;
        _intervalInput.Value = 100;
        _intervalInput.Increment = 10;
        settingsGroup.Controls.Add(_intervalInput);
        settingsGroup.Controls.Add(CreateLabel("毫秒", 195, 37));

        settingsGroup.Controls.Add(CreateLabel("鼠标键", 280, 37));
        _buttonInput.SetBounds(350, 32, 145, 30);
        _buttonInput.DropDownStyle = ComboBoxStyle.DropDownList;
        _buttonInput.Items.AddRange(["左键", "右键", "中键"]);
        _buttonInput.SelectedIndex = 0;
        settingsGroup.Controls.Add(_buttonInput);

        settingsGroup.Controls.Add(CreateLabel("点击方式", 18, 82));
        _clickTypeInput.SetBounds(92, 77, 128, 30);
        _clickTypeInput.DropDownStyle = ComboBoxStyle.DropDownList;
        _clickTypeInput.Items.AddRange(["单击", "双击"]);
        _clickTypeInput.SelectedIndex = 0;
        settingsGroup.Controls.Add(_clickTypeInput);

        _infiniteInput.Text = "持续点击";
        _infiniteInput.Checked = true;
        _infiniteInput.SetBounds(280, 79, 98, 27);
        _infiniteInput.CheckedChanged += (_, _) => UpdateCountControls();
        settingsGroup.Controls.Add(_infiniteInput);

        _countInput.SetBounds(380, 77, 88, 30);
        _countInput.Minimum = 1;
        _countInput.Maximum = 999999;
        _countInput.Value = 100;
        settingsGroup.Controls.Add(_countInput);
        settingsGroup.Controls.Add(CreateLabel("次", 474, 82));

        var positionGroup = CreateGroup("点击位置", new Point(20, 231), new Size(520, 139));
        _currentPositionInput.Text = "跟随鼠标当前位置";
        _currentPositionInput.Checked = true;
        _currentPositionInput.SetBounds(18, 31, 170, 28);
        _currentPositionInput.CheckedChanged += (_, _) => UpdatePositionControls();
        positionGroup.Controls.Add(_currentPositionInput);

        _fixedPositionInput.Text = "固定坐标";
        _fixedPositionInput.SetBounds(207, 31, 105, 28);
        _fixedPositionInput.CheckedChanged += (_, _) => UpdatePositionControls();
        positionGroup.Controls.Add(_fixedPositionInput);

        var captureButton = new Button
        {
            Text = "取坐标 F7",
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.White,
            ForeColor = Color.FromArgb(45, 55, 72)
        };
        captureButton.FlatAppearance.BorderColor = Color.FromArgb(204, 211, 222);
        captureButton.SetBounds(294, 27, 96, 36);
        captureButton.Click += (_, _) => CapturePosition();
        positionGroup.Controls.Add(captureButton);

        _floatingTargetButton.Text = "放悬浮点";
        _floatingTargetButton.FlatStyle = FlatStyle.Flat;
        _floatingTargetButton.BackColor = Color.FromArgb(48, 105, 232);
        _floatingTargetButton.ForeColor = Color.White;
        _floatingTargetButton.FlatAppearance.BorderSize = 0;
        _floatingTargetButton.SetBounds(399, 27, 96, 36);
        _floatingTargetButton.Click += (_, _) => ToggleFloatingTarget();
        positionGroup.Controls.Add(_floatingTargetButton);

        positionGroup.Controls.Add(CreateLabel("X", 21, 80));
        ConfigureCoordinateInput(_xInput, 44, 75);
        positionGroup.Controls.Add(_xInput);
        positionGroup.Controls.Add(CreateLabel("Y", 174, 80));
        ConfigureCoordinateInput(_yInput, 197, 75);
        positionGroup.Controls.Add(_yInput);

        _restorePositionInput.Text = "点击后恢复鼠标位置";
        _restorePositionInput.Checked = true;
        _restorePositionInput.SetBounds(326, 77, 178, 27);
        positionGroup.Controls.Add(_restorePositionInput);

        var hotkeyPanel = new Panel
        {
            BackColor = Color.FromArgb(234, 240, 255),
            Location = new Point(20, 385),
            Size = new Size(520, 58)
        };
        hotkeyPanel.Controls.Add(new Label
        {
            AutoSize = false,
            Text = "F6  开始 / 暂停       F7  获取坐标       F8  紧急停止",
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font(Font.FontFamily, 10F, FontStyle.Bold),
            ForeColor = Color.FromArgb(49, 78, 146),
            Dock = DockStyle.Fill
        });

        _startButton.Text = "开始连点  F6";
        _startButton.BackColor = Color.FromArgb(48, 105, 232);
        _startButton.ForeColor = Color.White;
        _startButton.FlatStyle = FlatStyle.Flat;
        _startButton.FlatAppearance.BorderSize = 0;
        _startButton.Font = new Font(Font.FontFamily, 11F, FontStyle.Bold);
        _startButton.SetBounds(20, 460, 335, 54);
        _startButton.Click += (_, _) => ToggleClicking();

        _stopButton.Text = "停止  F8";
        _stopButton.BackColor = Color.White;
        _stopButton.ForeColor = Color.FromArgb(191, 49, 63);
        _stopButton.FlatStyle = FlatStyle.Flat;
        _stopButton.FlatAppearance.BorderColor = Color.FromArgb(231, 175, 181);
        _stopButton.Font = new Font(Font.FontFamily, 10F, FontStyle.Bold);
        _stopButton.SetBounds(367, 460, 173, 54);
        _stopButton.Click += (_, _) => StopClicking();

        var statusPanel = new Panel
        {
            BackColor = Color.White,
            Location = new Point(20, 529),
            Size = new Size(520, 43),
            BorderStyle = BorderStyle.FixedSingle
        };
        _statusLabel.AutoSize = true;
        _statusLabel.Location = new Point(14, 10);
        _statusLabel.Font = new Font(Font.FontFamily, 9.5F, FontStyle.Bold);
        statusPanel.Controls.Add(_statusLabel);
        _counterLabel.AutoSize = false;
        _counterLabel.TextAlign = ContentAlignment.MiddleRight;
        _counterLabel.SetBounds(250, 7, 252, 27);
        _counterLabel.ForeColor = Color.FromArgb(105, 114, 130);
        statusPanel.Controls.Add(_counterLabel);

        Controls.AddRange([
            title, subtitle, _backendLabel, settingsGroup, positionGroup, hotkeyPanel,
            _startButton, _stopButton, statusPanel
        ]);
    }

    private static GroupBox CreateGroup(string text, Point location, Size size) => new()
    {
        Text = text,
        Location = location,
        Size = size,
        BackColor = Color.White,
        ForeColor = Color.FromArgb(45, 55, 72),
        Padding = new Padding(12)
    };

    private static Label CreateLabel(string text, int x, int y) => new()
    {
        AutoSize = true,
        Text = text,
        Location = new Point(x, y),
        ForeColor = Color.FromArgb(75, 85, 102)
    };

    private static void ConfigureCoordinateInput(NumericUpDown input, int x, int y)
    {
        input.SetBounds(x, y, 110, 30);
        input.Minimum = -32768;
        input.Maximum = 32767;
    }

    private void BuildModernInterface()
    {
        SuspendLayout();

        Color ink = Color.FromArgb(28, 38, 55);
        Color muted = Color.FromArgb(103, 113, 130);
        Color primary = Color.FromArgb(37, 91, 218);

        var title = new Label
        {
            AutoSize = false,
            AutoEllipsis = true,
            Text = "鼠标连点器",
            Font = new Font(Font.FontFamily, 16F, FontStyle.Bold),
            ForeColor = ink,
            Location = new Point(24, 16),
            Size = new Size(300, 34),
            TextAlign = ContentAlignment.MiddleLeft
        };

        var subtitle = new Label
        {
            AutoSize = false,
            AutoEllipsis = true,
            Text = "全局热键控制 · 固定坐标 · 悬浮点击点",
            Font = new Font(Font.FontFamily, 9F),
            ForeColor = muted,
            Location = new Point(26, 50),
            Size = new Size(360, 24),
            TextAlign = ContentAlignment.MiddleLeft
        };

        _backendLabel.AutoSize = false;
        _backendLabel.TextAlign = ContentAlignment.MiddleCenter;
        _backendLabel.SetBounds(430, 25, 246, 36);
        _backendLabel.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold);
        _backendLabel.AutoEllipsis = true;
        _backendLabel.Padding = new Padding(10, 0, 10, 0);
        _backendLabel.Radius = 9;

        RoundedPanel settingsCard = CreateModernCard(new Point(24, 90), new Size(652, 150));
        settingsCard.Controls.Add(CreateModernSectionTitle("点击设置", 22, 13));
        settingsCard.Controls.Add(CreateModernLabel("点击间隔", 22, 55));
        ConfigureModernNumeric(_intervalInput, 110, 48, 118);
        _intervalInput.Minimum = 1;
        _intervalInput.Maximum = 60000;
        _intervalInput.Value = 100;
        _intervalInput.Increment = 10;
        settingsCard.Controls.Add(_intervalInput);
        settingsCard.Controls.Add(CreateModernLabel("毫秒", 240, 55));

        settingsCard.Controls.Add(CreateModernLabel("鼠标按键", 340, 55));
        ConfigureModernCombo(_buttonInput, 430, 48, 196);
        _buttonInput.Items.AddRange(["左键", "右键", "中键"]);
        _buttonInput.SelectedIndex = 0;
        settingsCard.Controls.Add(_buttonInput);

        settingsCard.Controls.Add(CreateModernLabel("点击方式", 22, 105));
        ConfigureModernCombo(_clickTypeInput, 110, 98, 178);
        _clickTypeInput.Items.AddRange(["单击", "双击"]);
        _clickTypeInput.SelectedIndex = 0;
        settingsCard.Controls.Add(_clickTypeInput);

        _infiniteInput.Text = "持续点击";
        _infiniteInput.Checked = true;
        _infiniteInput.SetBounds(340, 101, 104, 30);
        _infiniteInput.ForeColor = ink;
        _infiniteInput.CheckedChanged += (_, _) => UpdateCountControls();
        settingsCard.Controls.Add(_infiniteInput);

        ConfigureModernNumeric(_countInput, 450, 98, 120);
        _countInput.Minimum = 1;
        _countInput.Maximum = 999999;
        _countInput.Value = 100;
        settingsCard.Controls.Add(_countInput);
        settingsCard.Controls.Add(CreateModernLabel("次", 582, 105));

        RoundedPanel positionCard = CreateModernCard(new Point(24, 256), new Size(652, 164));
        positionCard.Controls.Add(CreateModernSectionTitle("点击位置", 22, 13));
        _currentPositionInput.Text = "跟随鼠标当前位置";
        _currentPositionInput.Checked = true;
        _currentPositionInput.SetBounds(22, 47, 190, 32);
        _currentPositionInput.ForeColor = ink;
        _currentPositionInput.CheckedChanged += (_, _) => UpdatePositionControls();
        positionCard.Controls.Add(_currentPositionInput);

        _fixedPositionInput.Text = "固定坐标";
        _fixedPositionInput.SetBounds(224, 47, 116, 32);
        _fixedPositionInput.ForeColor = ink;
        _fixedPositionInput.CheckedChanged += (_, _) => UpdatePositionControls();
        positionCard.Controls.Add(_fixedPositionInput);

        var captureButton = new ModernButton
        {
            Text = "获取坐标",
            BackColor = Color.FromArgb(238, 242, 248),
            HoverColor = Color.FromArgb(226, 233, 243),
            ForeColor = Color.FromArgb(55, 69, 91),
            Radius = 8
        };
        captureButton.SetBounds(360, 43, 124, 40);
        captureButton.Click += (_, _) => CapturePosition();
        positionCard.Controls.Add(captureButton);

        _floatingTargetButton.Text = "悬浮点";
        _floatingTargetButton.BackColor = primary;
        _floatingTargetButton.HoverColor = Color.FromArgb(39, 87, 202);
        _floatingTargetButton.ForeColor = Color.White;
        _floatingTargetButton.Radius = 8;
        _floatingTargetButton.SetBounds(496, 43, 130, 40);
        _floatingTargetButton.Click += (_, _) => ToggleFloatingTarget();
        positionCard.Controls.Add(_floatingTargetButton);

        positionCard.Controls.Add(CreateModernLabel("X 坐标", 22, 113));
        ConfigureModernNumeric(_xInput, 82, 106, 128);
        _xInput.Minimum = -32768;
        _xInput.Maximum = 32767;
        positionCard.Controls.Add(_xInput);
        positionCard.Controls.Add(CreateModernLabel("Y 坐标", 238, 113));
        ConfigureModernNumeric(_yInput, 298, 106, 128);
        _yInput.Minimum = -32768;
        _yInput.Maximum = 32767;
        positionCard.Controls.Add(_yInput);

        _restorePositionInput.Text = "点击后恢复";
        _restorePositionInput.Checked = true;
        _restorePositionInput.SetBounds(462, 109, 156, 30);
        _restorePositionInput.ForeColor = ink;
        positionCard.Controls.Add(_restorePositionInput);

        var hotkeyPanel = new RoundedPanel
        {
            BackColor = Color.FromArgb(237, 242, 252),
            BorderColor = Color.FromArgb(220, 229, 247),
            Radius = 10,
            Location = new Point(24, 436),
            Size = new Size(652, 56)
        };
        AddModernHotkey(hotkeyPanel, "F6", "开始 / 暂停", 22);
        AddModernHotkey(hotkeyPanel, "F7", "获取坐标", 229);
        AddModernHotkey(hotkeyPanel, "F8", "紧急停止", 436);

        _startButton.Text = "开始连点  F6";
        _startButton.BackColor = primary;
        _startButton.HoverColor = Color.FromArgb(39, 87, 202);
        _startButton.ForeColor = Color.White;
        _startButton.Font = new Font(Font.FontFamily, 11F, FontStyle.Bold);
        _startButton.Radius = 9;
        _startButton.SetBounds(24, 508, 430, 56);
        _startButton.Click += (_, _) => ToggleClicking();

        _stopButton.Text = "停止  F8";
        _stopButton.BackColor = Color.FromArgb(255, 242, 244);
        _stopButton.HoverColor = Color.FromArgb(252, 228, 232);
        _stopButton.ForeColor = Color.FromArgb(191, 49, 63);
        _stopButton.BorderColor = Color.FromArgb(241, 196, 202);
        _stopButton.BorderWidth = 1.2F;
        _stopButton.Radius = 9;
        _stopButton.Font = new Font(Font.FontFamily, 10F, FontStyle.Bold);
        _stopButton.SetBounds(466, 508, 210, 56);
        _stopButton.Click += (_, _) => StopClicking();

        RoundedPanel statusPanel = CreateModernCard(new Point(24, 580), new Size(652, 48));
        statusPanel.Radius = 10;
        _statusLabel.AutoSize = true;
        _statusLabel.Location = new Point(18, 13);
        _statusLabel.Font = new Font(Font.FontFamily, 9F, FontStyle.Bold);
        statusPanel.Controls.Add(_statusLabel);
        _counterLabel.AutoSize = false;
        _counterLabel.TextAlign = ContentAlignment.MiddleRight;
        _counterLabel.SetBounds(250, 10, 380, 27);
        _counterLabel.ForeColor = muted;
        _counterLabel.AutoEllipsis = true;
        statusPanel.Controls.Add(_counterLabel);

        Controls.AddRange([
            title, subtitle, _backendLabel, settingsCard, positionCard, hotkeyPanel,
            _startButton, _stopButton, statusPanel
        ]);

        ResumeLayout(false);
    }

    private static RoundedPanel CreateModernCard(Point location, Size size) => new()
    {
        Location = location,
        Size = size,
        BackColor = Color.White,
        BorderColor = Color.FromArgb(226, 232, 241),
        Radius = 14
    };

    private static Label CreateModernSectionTitle(string text, int x, int y) => new()
    {
        AutoSize = true,
        Text = text,
        Location = new Point(x, y),
        Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold),
        ForeColor = Color.FromArgb(31, 46, 70)
    };

    private static Label CreateModernLabel(string text, int x, int y) => new()
    {
        AutoSize = true,
        Text = text,
        Location = new Point(x, y),
        ForeColor = Color.FromArgb(92, 104, 124)
    };

    private static void ConfigureModernNumeric(NumericUpDown input, int x, int y, int width)
    {
        input.SetBounds(x, y, width, 34);
        input.BorderStyle = BorderStyle.FixedSingle;
        input.BackColor = Color.FromArgb(249, 251, 254);
        input.ForeColor = Color.FromArgb(31, 46, 70);
        input.Font = new Font("Microsoft YaHei UI", 9.25F);
    }

    private static void ConfigureModernCombo(ComboBox input, int x, int y, int width)
    {
        input.SetBounds(x, y, width, 34);
        input.DropDownStyle = ComboBoxStyle.DropDownList;
        input.FlatStyle = FlatStyle.Flat;
        input.BackColor = Color.FromArgb(249, 251, 254);
        input.ForeColor = Color.FromArgb(31, 46, 70);
        input.Font = new Font("Microsoft YaHei UI", 9.25F);
    }

    private static void AddModernHotkey(Control parent, string key, string description, int x)
    {
        var keyLabel = new RoundedLabel
        {
            Text = key,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Microsoft YaHei UI", 8.5F, FontStyle.Bold),
            ForeColor = Color.FromArgb(45, 92, 201),
            BackColor = Color.FromArgb(218, 228, 252),
            Radius = 8
        };
        keyLabel.SetBounds(x, 12, 44, 32);
        parent.Controls.Add(keyLabel);
        parent.Controls.Add(new Label
        {
            AutoSize = false,
            Text = description,
            TextAlign = ContentAlignment.MiddleLeft,
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Bold),
            ForeColor = Color.FromArgb(55, 76, 124),
            Location = new Point(x + 54, 12),
            Size = new Size(126, 32)
        });
    }

    private void UpdatePositionControls()
    {
        bool enabled = _fixedPositionInput.Checked;
        _xInput.Enabled = enabled;
        _yInput.Enabled = enabled;
        _restorePositionInput.Enabled = enabled;
    }

    private void UpdateCountControls()
    {
        _countInput.Enabled = !_infiniteInput.Checked;
    }

    private void CapturePosition()
    {
        if (!NativeMethods.GetCursorPos(out NativeMethods.Point point))
        {
            ShowNativeError("无法读取当前鼠标坐标");
            return;
        }

        _xInput.Value = Math.Clamp(point.X, (int)_xInput.Minimum, (int)_xInput.Maximum);
        _yInput.Value = Math.Clamp(point.Y, (int)_yInput.Minimum, (int)_yInput.Maximum);
        _fixedPositionInput.Checked = true;
        _counterLabel.Text = $"已获取坐标：({point.X}, {point.Y})";
    }

    private void ToggleFloatingTarget()
    {
        if (_floatingTarget is { IsDisposed: false, Visible: true })
        {
            _floatingTarget.Hide();
            _floatingTargetButton.Text = "悬浮点";
            return;
        }

        if (_floatingTarget is null || _floatingTarget.IsDisposed)
        {
            if (!NativeMethods.GetCursorPos(out NativeMethods.Point cursor))
            {
                cursor = new NativeMethods.Point { X = Screen.PrimaryScreen?.Bounds.Width / 2 ?? 400, Y = Screen.PrimaryScreen?.Bounds.Height / 2 ?? 300 };
            }

            _floatingTarget = new FloatingTargetForm(new Point(cursor.X, cursor.Y));
            _floatingTarget.CenterChanged += (_, center) => SetFixedPosition(center);
            _floatingTarget.ToggleRequested += (_, _) => ToggleClicking();
            _floatingTarget.FormClosed += (_, _) =>
            {
                _floatingTarget = null;
                _floatingTargetButton.Text = "悬浮点";
            };
        }

        SetFixedPosition(_floatingTarget.TargetCenter);
        _floatingTarget.SetRunning(_clickCancellation is not null);
        _floatingTarget.Show();
        _floatingTarget.BringToFront();
        _floatingTargetButton.Text = "隐藏悬浮点";
        _counterLabel.Text = "拖动悬浮点定位，单击它即可开始";
    }

    private void SetFixedPosition(Point center)
    {
        _xInput.Value = Math.Clamp(center.X, (int)_xInput.Minimum, (int)_xInput.Maximum);
        _yInput.Value = Math.Clamp(center.Y, (int)_yInput.Minimum, (int)_yInput.Maximum);
        _fixedPositionInput.Checked = true;
    }

    private void ToggleClicking()
    {
        if (_clickCancellation is not null)
        {
            StopClicking();
            return;
        }

        StartClicking();
    }

    private async Task WatchEmergencyStopAsync(CancellationToken token)
    {
        bool wasPressed = false;

        try
        {
            while (!token.IsCancellationRequested)
            {
                bool isPressed = (NativeMethods.GetAsyncKeyState((int)Keys.F8) & 0x8000) != 0;
                if (isPressed && !wasPressed && IsHandleCreated && !IsDisposed)
                {
                    BeginInvoke(StopClicking);
                }

                wasPressed = isPressed;
                await Task.Delay(25, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when the program closes.
        }
        catch (InvalidOperationException)
        {
            // The form handle was destroyed while an emergency stop was being queued.
        }
    }

    private void StartClicking()
    {
        var settings = new ClickSettings(
            IntervalMilliseconds: (int)_intervalInput.Value,
            MouseButton: (MouseButtonKind)_buttonInput.SelectedIndex,
            IsDoubleClick: _clickTypeInput.SelectedIndex == 1,
            UseFixedPosition: _fixedPositionInput.Checked,
            X: (int)_xInput.Value,
            Y: (int)_yInput.Value,
            RestorePosition: _restorePositionInput.Checked,
            MaximumClicks: _infiniteInput.Checked ? null : (long)_countInput.Value);

        _completedClicks = 0;
        var cancellation = new CancellationTokenSource();
        _clickCancellation = cancellation;
        SetRunningState(true);
        _ = RunClickLoopAsync(settings, cancellation);
    }

    private void StopClicking()
    {
        CancellationTokenSource? cancellation = _clickCancellation;
        if (cancellation is null)
        {
            return;
        }

        _clickCancellation = null;
        cancellation.Cancel();
        SetRunningState(false);
        _counterLabel.Text = $"本次已完成 {_completedClicks:N0} 次";
    }

    private async Task RunClickLoopAsync(ClickSettings settings, CancellationTokenSource cancellation)
    {
        CancellationToken token = cancellation.Token;
        try
        {
            while (!token.IsCancellationRequested &&
                   (settings.MaximumClicks is null || _completedClicks < settings.MaximumClicks))
            {
                PerformClick(settings);
                _completedClicks++;

                if (_completedClicks == 1 || _completedClicks % 10 == 0)
                {
                    BeginInvoke(() => _counterLabel.Text = $"已完成 {_completedClicks:N0} 次");
                }

                await Task.Delay(settings.IntervalMilliseconds, token).ConfigureAwait(false);
            }

            if (!token.IsCancellationRequested)
            {
                BeginInvoke(() =>
                {
                    if (ReferenceEquals(_clickCancellation, cancellation))
                    {
                        _clickCancellation = null;
                        SetRunningState(false);
                        _counterLabel.Text = $"已按计划完成 {_completedClicks:N0} 次";
                    }
                });
            }
        }
        catch (OperationCanceledException)
        {
            // Expected when the user pauses or stops.
        }
        catch (Exception exception)
        {
            BeginInvoke(() =>
            {
                if (ReferenceEquals(_clickCancellation, cancellation))
                {
                    _clickCancellation = null;
                    SetRunningState(false);
                    MessageBox.Show(this, exception.Message, "连点失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            });
        }
        finally
        {
            cancellation.Dispose();
        }
    }

    private void PerformClick(ClickSettings settings)
    {
        NativeMethods.Point originalPosition = default;
        bool shouldRestore = settings.UseFixedPosition && settings.RestorePosition;

        if (shouldRestore && !NativeMethods.GetCursorPos(out originalPosition))
        {
            shouldRestore = false;
        }

        if (settings.UseFixedPosition)
        {
            if (!_interceptionBackend.TryMoveCursor(settings.X, settings.Y))
            {
                NativeMethods.MoveCursorWithFallback(settings.X, settings.Y);
            }
        }

        SendClick(settings.MouseButton);
        if (settings.IsDoubleClick)
        {
            Thread.Sleep(45);
            SendClick(settings.MouseButton);
        }

        if (shouldRestore)
        {
            try
            {
                if (!_interceptionBackend.TryMoveCursor(originalPosition.X, originalPosition.Y))
                {
                    NativeMethods.MoveCursorWithFallback(originalPosition.X, originalPosition.Y);
                }
            }
            catch (Win32Exception)
            {
                // Restoring the pointer is optional; never stop clicking only because a game keeps it locked.
            }
        }
    }

    private void SendClick(MouseButtonKind button)
    {
        if (!_interceptionBackend.TryClick(button))
        {
            NativeMethods.SendMouseClick(button);
        }
    }

    private void UpdateBackendLabel()
    {
        bool available = _interceptionBackend.IsAvailable;
        string fullStatus = _interceptionBackend.Status;
        _backendLabel.Text = available
            ? "Interception 已启用"
            : fullStatus.Contains("重启") || fullStatus.Contains("未捕获")
                ? "驱动 · 等待重启"
                : "Windows · 后备输入";
        _toolTip.SetToolTip(_backendLabel, fullStatus);
        _backendLabel.ForeColor = available
            ? Color.FromArgb(19, 128, 76)
            : Color.FromArgb(171, 99, 15);
        _backendLabel.BackColor = available
            ? Color.FromArgb(224, 247, 235)
            : Color.FromArgb(255, 244, 219);
    }

    private void SetRunningState(bool running)
    {
        _statusLabel.Text = running ? "●  正在连点" : "●  已停止";
        _statusLabel.ForeColor = running ? Color.FromArgb(29, 151, 91) : Color.FromArgb(111, 120, 136);
        _startButton.Text = running ? "暂停连点  F6" : "开始连点  F6";
        _startButton.BackColor = running ? Color.FromArgb(227, 144, 34) : Color.FromArgb(48, 105, 232);
        _startButton.HoverColor = running ? Color.FromArgb(204, 123, 22) : Color.FromArgb(39, 87, 202);

        _intervalInput.Enabled = !running;
        _buttonInput.Enabled = !running;
        _clickTypeInput.Enabled = !running;
        _currentPositionInput.Enabled = !running;
        _fixedPositionInput.Enabled = !running;
        _infiniteInput.Enabled = !running;
        _countInput.Enabled = !running && !_infiniteInput.Checked;
        _xInput.Enabled = !running && _fixedPositionInput.Checked;
        _yInput.Enabled = !running && _fixedPositionInput.Checked;
        _restorePositionInput.Enabled = !running && _fixedPositionInput.Checked;
        _floatingTargetButton.Enabled = !running || _floatingTarget is { Visible: true };
        _floatingTarget?.SetRunning(running);

        if (!running && string.IsNullOrWhiteSpace(_counterLabel.Text))
        {
            _counterLabel.Text = "等待开始";
        }
    }

    private void ShowNativeError(string message)
    {
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        MessageBox.Show(this, $"{message}：{error.Message}", "操作失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
    }

    private sealed record ClickSettings(
        int IntervalMilliseconds,
        MouseButtonKind MouseButton,
        bool IsDoubleClick,
        bool UseFixedPosition,
        int X,
        int Y,
        bool RestorePosition,
        long? MaximumClicks);
}

internal static class RoundedGeometry
{
    internal static GraphicsPath Create(Rectangle bounds, int radius)
    {
        int diameter = Math.Max(2, radius * 2);
        var path = new GraphicsPath();
        path.AddArc(bounds.Left, bounds.Top, diameter, diameter, 180, 90);
        path.AddArc(bounds.Right - diameter, bounds.Top, diameter, diameter, 270, 90);
        path.AddArc(bounds.Right - diameter, bounds.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(bounds.Left, bounds.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }
}

internal sealed class RoundedPanel : Panel
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Radius { get; set; } = 12;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color BorderColor { get; set; } = Color.Transparent;

    internal RoundedPanel()
    {
        DoubleBuffered = true;
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width > 0 && Height > 0)
        {
            using GraphicsPath path = RoundedGeometry.Create(new Rectangle(0, 0, Width, Height), Radius);
            Region = new Region(path);
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle bounds = new(0, 0, Width - 1, Height - 1);
        using GraphicsPath path = RoundedGeometry.Create(bounds, Radius);
        using var fill = new SolidBrush(BackColor);
        e.Graphics.FillPath(fill, path);
        if (BorderColor != Color.Transparent)
        {
            using var pen = new Pen(BorderColor, 1F);
            e.Graphics.DrawPath(pen, path);
        }
        base.OnPaint(e);
    }
}

internal sealed class RoundedLabel : Label
{
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Radius { get; set; } = 10;

    internal RoundedLabel()
    {
        SetStyle(ControlStyles.ResizeRedraw, true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width > 0 && Height > 0)
        {
            using GraphicsPath path = RoundedGeometry.Create(new Rectangle(0, 0, Width, Height), Radius);
            Region = new Region(path);
        }
    }
}

internal sealed class ModernButton : Button
{
    private bool _hovered;
    private bool _pressed;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal int Radius { get; set; } = 10;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color HoverColor { get; set; } = Color.Empty;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal Color BorderColor { get; set; } = Color.Transparent;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal float BorderWidth { get; set; }

    internal ModernButton()
    {
        FlatStyle = FlatStyle.Flat;
        FlatAppearance.BorderSize = 0;
        Cursor = Cursors.Hand;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Width > 0 && Height > 0)
        {
            using GraphicsPath path = RoundedGeometry.Create(new Rectangle(0, 0, Width, Height), Radius);
            Region = new Region(path);
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        _hovered = true;
        Invalidate();
        base.OnMouseEnter(e);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        _hovered = false;
        _pressed = false;
        Invalidate();
        base.OnMouseLeave(e);
    }

    protected override void OnMouseDown(MouseEventArgs mevent)
    {
        _pressed = true;
        Invalidate();
        base.OnMouseDown(mevent);
    }

    protected override void OnMouseUp(MouseEventArgs mevent)
    {
        _pressed = false;
        Invalidate();
        base.OnMouseUp(mevent);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        e.Graphics.Clear(Parent?.BackColor ?? SystemColors.Control);
        Rectangle bounds = new(0, 0, Width - 1, Height - 1);
        using GraphicsPath path = RoundedGeometry.Create(bounds, Radius);

        Color fillColor = !Enabled
            ? Color.FromArgb(232, 236, 243)
            : _hovered && HoverColor != Color.Empty ? HoverColor : BackColor;
        if (_pressed && Enabled)
        {
            fillColor = ControlPaint.Dark(fillColor, 0.05F);
        }

        using var fill = new SolidBrush(fillColor);
        e.Graphics.FillPath(fill, path);
        if (BorderWidth > 0 && BorderColor != Color.Transparent)
        {
            using var pen = new Pen(BorderColor, BorderWidth);
            e.Graphics.DrawPath(pen, path);
        }

        Color textColor = Enabled ? ForeColor : Color.FromArgb(150, 160, 176);
        TextRenderer.DrawText(
            e.Graphics,
            Text,
            Font,
            bounds,
            textColor,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
    }
}

internal sealed class FloatingTargetForm : Form
{
    private const int GwlExStyle = -20;
    private const int WsExTransparent = 0x00000020;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;

    private Point _dragOffset;
    private Point _mouseDownScreen;
    private bool _dragging;
    private bool _running;
    private bool _enforcingSquare;

    internal event EventHandler<Point>? CenterChanged;
    internal event EventHandler? ToggleRequested;

    internal Point TargetCenter => new(Left + Width / 2, Top + Height / 2);

    internal FloatingTargetForm(Point center)
    {
        Text = "悬浮点击点";
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        Size = new Size(54, 54);
        Location = new Point(center.X - Width / 2, center.Y - Height / 2);
        BackColor = Color.Magenta;
        TransparencyKey = Color.Magenta;
        Opacity = 0.88;
        DoubleBuffered = true;
        Cursor = Cursors.SizeAll;
        AutoScaleMode = AutoScaleMode.Dpi;

        MouseDown += HandleMouseDown;
        MouseMove += HandleMouseMove;
        MouseUp += HandleMouseUp;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams parameters = base.CreateParams;
            parameters.ExStyle |= WsExNoActivate | WsExToolWindow;
            return parameters;
        }
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        UpdateWindowRegion();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (!_enforcingSquare && Width != Height)
        {
            _enforcingSquare = true;
            int side = Math.Min(Width, Height);
            Size = new Size(side, side);
            _enforcingSquare = false;
        }

        if (IsHandleCreated)
        {
            UpdateWindowRegion();
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Rectangle circle = new(2, 2, Width - 5, Height - 5);
        Color fill = _running ? Color.FromArgb(30, 151, 91) : Color.FromArgb(49, 57, 70);
        Color accent = _running ? Color.FromArgb(159, 242, 196) : Color.FromArgb(104, 174, 255);
        using var brush = new SolidBrush(fill);
        using var border = new Pen(Color.White, 2F);
        using var accentPen = new Pen(accent, 2F);
        e.Graphics.FillEllipse(brush, circle);
        e.Graphics.DrawEllipse(border, circle);
        e.Graphics.DrawEllipse(accentPen, 7, 7, Width - 15, Height - 15);

        int centerX = Width / 2;
        int centerY = Height / 2;
        e.Graphics.DrawLine(accentPen, centerX - 10, centerY, centerX - 4, centerY);
        e.Graphics.DrawLine(accentPen, centerX + 4, centerY, centerX + 10, centerY);
        e.Graphics.DrawLine(accentPen, centerX, centerY - 10, centerX, centerY - 4);
        e.Graphics.DrawLine(accentPen, centerX, centerY + 4, centerX, centerY + 10);
        using var centerBrush = new SolidBrush(Color.White);
        e.Graphics.FillEllipse(centerBrush, centerX - 3, centerY - 3, 6, 6);
    }

    internal void SetRunning(bool running)
    {
        if (IsDisposed)
        {
            return;
        }

        _running = running;
        Opacity = running ? 0.68 : 0.88;
        Cursor = running ? Cursors.Default : Cursors.SizeAll;

        if (IsHandleCreated)
        {
            int style = NativeMethods.GetWindowLong(Handle, GwlExStyle);
            style |= WsExNoActivate;
            if (running)
            {
                style |= WsExTransparent;
            }
            else
            {
                style &= ~WsExTransparent;
            }

            NativeMethods.SetWindowLong(Handle, GwlExStyle, style);
        }

        Invalidate();
    }

    private void HandleMouseDown(object? sender, MouseEventArgs e)
    {
        if (_running || e.Button != MouseButtons.Left)
        {
            return;
        }

        _dragOffset = e.Location;
        _mouseDownScreen = MousePosition;
        _dragging = false;
        Capture = true;
    }

    private void HandleMouseMove(object? sender, MouseEventArgs e)
    {
        if (_running || e.Button != MouseButtons.Left || !Capture)
        {
            return;
        }

        Point current = MousePosition;
        if (!_dragging && (Math.Abs(current.X - _mouseDownScreen.X) > 4 || Math.Abs(current.Y - _mouseDownScreen.Y) > 4))
        {
            _dragging = true;
        }

        if (_dragging)
        {
            Location = new Point(current.X - _dragOffset.X, current.Y - _dragOffset.Y);
            CenterChanged?.Invoke(this, TargetCenter);
        }
    }

    private void HandleMouseUp(object? sender, MouseEventArgs e)
    {
        if (_running || e.Button != MouseButtons.Left)
        {
            return;
        }

        Capture = false;
        if (!_dragging)
        {
            ToggleRequested?.Invoke(this, EventArgs.Empty);
        }
    }

    private void UpdateWindowRegion()
    {
        using var path = new GraphicsPath();
        path.AddEllipse(ClientRectangle);
        Region = new Region(path);
    }
}

internal enum MouseButtonKind
{
    Left,
    Right,
    Middle
}

internal static class NativeMethods
{
    private const uint InputMouse = 0;
    private const uint MouseEventLeftDown = 0x0002;
    private const uint MouseEventLeftUp = 0x0004;
    private const uint MouseEventRightDown = 0x0008;
    private const uint MouseEventRightUp = 0x0010;
    private const uint MouseEventMiddleDown = 0x0020;
    private const uint MouseEventMiddleUp = 0x0040;
    private const uint MouseEventMove = 0x0001;
    private const uint MouseEventVirtualDesk = 0x4000;
    private const uint MouseEventAbsolute = 0x8000;
    private const int SmXVirtualScreen = 76;
    private const int SmYVirtualScreen = 77;
    private const int SmCxVirtualScreen = 78;
    private const int SmCyVirtualScreen = 79;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool RegisterHotKey(IntPtr windowHandle, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnregisterHotKey(IntPtr windowHandle, int id);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    internal static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int GetWindowLong(IntPtr windowHandle, int index);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern int SetWindowLong(IntPtr windowHandle, int index, int value);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    internal static void MoveCursorWithFallback(int x, int y)
    {
        if (SetCursorPos(x, y))
        {
            return;
        }

        int virtualLeft = GetSystemMetrics(SmXVirtualScreen);
        int virtualTop = GetSystemMetrics(SmYVirtualScreen);
        int virtualWidth = Math.Max(1, GetSystemMetrics(SmCxVirtualScreen));
        int virtualHeight = Math.Max(1, GetSystemMetrics(SmCyVirtualScreen));
        int normalizedX = (int)Math.Clamp(
            (long)(x - virtualLeft) * 65535 / Math.Max(1, virtualWidth - 1),
            0,
            65535);
        int normalizedY = (int)Math.Clamp(
            (long)(y - virtualTop) * 65535 / Math.Max(1, virtualHeight - 1),
            0,
            65535);

        Input[] input =
        [
            new Input
            {
                Type = InputMouse,
                Data = new InputUnion
                {
                    Mouse = new MouseInput
                    {
                        X = normalizedX,
                        Y = normalizedY,
                        Flags = MouseEventMove | MouseEventAbsolute | MouseEventVirtualDesk
                    }
                }
            }
        ];

        if (SendInput(1, input, Marshal.SizeOf<Input>()) != 1)
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "游戏阻止了模拟鼠标移动。请右键以管理员身份运行连点器，并优先使用窗口化或无边框窗口模式。");
        }
    }

    internal static void SendMouseClick(MouseButtonKind button)
    {
        (uint down, uint up) = button switch
        {
            MouseButtonKind.Left => (MouseEventLeftDown, MouseEventLeftUp),
            MouseButtonKind.Right => (MouseEventRightDown, MouseEventRightUp),
            MouseButtonKind.Middle => (MouseEventMiddleDown, MouseEventMiddleUp),
            _ => throw new ArgumentOutOfRangeException(nameof(button))
        };

        Input[] inputs =
        [
            CreateMouseInput(down),
            CreateMouseInput(up)
        ];

        uint sent = SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
        if (sent != inputs.Length)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows 未能发送鼠标点击。");
        }
    }

    private static Input CreateMouseInput(uint flags) => new()
    {
        Type = InputMouse,
        Data = new InputUnion
        {
            Mouse = new MouseInput { Flags = flags }
        }
    };

    [StructLayout(LayoutKind.Sequential)]
    internal struct Point
    {
        internal int X;
        internal int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        internal uint Type;
        internal InputUnion Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)]
        internal MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        internal int X;
        internal int Y;
        internal uint MouseData;
        internal uint Flags;
        internal uint Time;
        internal UIntPtr ExtraInfo;
    }
}

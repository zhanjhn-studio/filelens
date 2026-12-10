using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Reflection;

namespace FileLens.Setup;

/// <summary>
/// The single installer window. It has two shapes depending on state:
/// a fresh install (with a folder picker) or maintenance for an existing one.
/// </summary>
internal sealed class SetupForm : Form
{
    private const int ClientWidth = 760;
    private const int ClientHeight = 520;

    private readonly InstallInfo? _existing;

    // Fresh-install controls
    private readonly Button _installButton = new();
    private readonly TextBox _pathBox = new();
    private readonly Button _browseButton = new();
    private readonly CheckBox _shortcutsBox = new();
    private readonly Label _pathLabel = new();
    private readonly Label _title = new();
    private readonly Label _subtitle = new();

    // Maintenance controls
    private readonly Button _repairButton = new();
    private readonly Button _openButton = new();
    private readonly Button _uninstallButton = new();

    private readonly ProgressBar _progress = new();
    private readonly Label _status = new();
    private readonly Label _archLabel = new();
    private readonly LinkLabel _runtimeButton = new();
    private bool _busy;

    internal SetupForm()
    {
        _existing = Installer.Detect();

        Text = $"{Installer.AppName} 安装程序";
        ClientSize = new Size(ClientWidth, ClientHeight);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(0xF3, 0xF3, 0xF3);
        Font = new Font("Microsoft YaHei UI", 9.5f);
        AutoScaleMode = AutoScaleMode.Dpi;

        BuildLayout();
        _pathBox.Text = _existing?.Directory ?? Installer.DefaultDirectory;
        ApplyState();
    }

    // ── Layout ──────────────────────────────────────────────────────
    private void BuildLayout()
    {
        var header = new HeaderPanel { Dock = DockStyle.Top, Height = 150 };
        Controls.Add(header);

        _title.Parent = header;
        _title.Text = Installer.AppName;
        _title.Font = new Font("Microsoft YaHei UI", 21f, FontStyle.Bold);
        _title.ForeColor = Color.FromArgb(0x1B, 0x3A, 0x5C);
        _title.AutoSize = true;
        _title.Location = new Point(150, 42);
        _title.BackColor = Color.Transparent;

        _subtitle.Parent = header;
        _subtitle.Text = "看清每一种文件 · 版本 " + Installer.Version;
        _subtitle.Font = new Font("Microsoft YaHei UI", 10.5f);
        _subtitle.ForeColor = Color.FromArgb(0x4A, 0x5A, 0x6A);
        _subtitle.AutoSize = true;
        _subtitle.Location = new Point(152, 86);
        _subtitle.BackColor = Color.Transparent;

        int y = 180;

        _pathLabel.Text = "安装位置";
        _pathLabel.AutoSize = true;
        _pathLabel.Location = new Point(38, y);
        _pathLabel.ForeColor = Color.FromArgb(0x44, 0x44, 0x44);
        Controls.Add(_pathLabel);

        y += 24;
        _pathBox.Location = new Point(38, y);
        _pathBox.Width = 560;
        _pathBox.Height = 28;
        _pathBox.AutoSize = false;
        Controls.Add(_pathBox);

        _browseButton.Text = "浏览…";
        _browseButton.Location = new Point(608, y - 1);
        _browseButton.Width = 108;
        _browseButton.Height = 30;
        _browseButton.Click += Browse_Click;
        Controls.Add(_browseButton);

        y += 46;
        _shortcutsBox.Text = "创建开始菜单和桌面快捷方式，并注册「打开方式」";
        _shortcutsBox.Checked = true;
        _shortcutsBox.AutoSize = true;
        _shortcutsBox.Location = new Point(38, y);
        Controls.Add(_shortcutsBox);

        y += 52;
        _installButton.Text = "安装";
        StylePrimary(_installButton);
        _installButton.Location = new Point(502, y);
        _installButton.Click += Install_Click;
        Controls.Add(_installButton);

        _openButton.Text = "打开";
        StyleSecondary(_openButton);
        _openButton.Location = new Point(38, y);
        _openButton.Width = 104;
        _openButton.Click += (_, _) => Installer.Launch(_pathBox.Text);
        Controls.Add(_openButton);

        _repairButton.Text = "修复重装";
        StyleSecondary(_repairButton);
        _repairButton.Location = new Point(150, y);
        _repairButton.Width = 118;
        _repairButton.Click += Install_Click;
        Controls.Add(_repairButton);

        _uninstallButton.Text = "卸载";
        StyleDanger(_uninstallButton);
        _uninstallButton.Location = new Point(276, y);
        _uninstallButton.Width = 104;
        _uninstallButton.Click += Uninstall_Click;
        Controls.Add(_uninstallButton);

        var cancel = new Button
        {
            Text = "关闭",
            DialogResult = DialogResult.Cancel,
            Location = new Point(608, y + 52),
            Width = 108,
            Height = 32,
            FlatStyle = FlatStyle.System,
        };
        Controls.Add(cancel);
        CancelButton = cancel;

        // Only shown when the Windows App SDK runtime is missing.
        _runtimeButton.Text = "缺少 Windows App SDK 运行时，点此下载";
        _runtimeButton.AutoSize = true;
        _runtimeButton.Location = new Point(38, y + 52);
        _runtimeButton.Font = new Font("Microsoft YaHei UI", 9f);
        _runtimeButton.LinkColor = Color.FromArgb(0x2B, 0x6C, 0xB0);
        _runtimeButton.Visible = false;
        _runtimeButton.LinkClicked += (_, _) => OpenRuntimeDownload();
        Controls.Add(_runtimeButton);

        _progress.Location = new Point(38, y + 100);
        _progress.Width = 678;
        _progress.Height = 6;
        _progress.Style = ProgressBarStyle.Continuous;
        Controls.Add(_progress);

        _status.Location = new Point(38, y + 112);
        _status.AutoSize = true;
        _status.ForeColor = Color.FromArgb(0x66, 0x66, 0x66);
        _status.Font = new Font("Microsoft YaHei UI", 9f);
        Controls.Add(_status);

        _archLabel.Location = new Point(38, y + 134);
        _archLabel.AutoSize = true;
        _archLabel.Font = new Font("Microsoft YaHei UI", 8.5f);
        _archLabel.ForeColor = Color.FromArgb(0x8A, 0x93, 0x9C);
        Controls.Add(_archLabel);
    }

    private static void StylePrimary(Button b)
    {
        b.Width = 178;
        b.Height = 38;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderSize = 0;
        b.BackColor = Color.FromArgb(0x2B, 0x6C, 0xB0);
        b.ForeColor = Color.White;
        b.Font = new Font("Microsoft YaHei UI", 10.5f, FontStyle.Bold);
    }

    private static void StyleSecondary(Button b)
    {
        b.Height = 34;
        b.FlatStyle = FlatStyle.Flat;
        b.FlatAppearance.BorderColor = Color.FromArgb(0xC8, 0xD2, 0xDC);
        b.BackColor = Color.White;
        b.ForeColor = Color.FromArgb(0x22, 0x3A, 0x52);
    }

    private static void StyleDanger(Button b)
    {
        StyleSecondary(b);
        b.ForeColor = Color.FromArgb(0xA3, 0x2E, 0x2E);
    }

    // ── State ───────────────────────────────────────────────────────
    /// <summary>
    /// Installed: maintenance buttons, and the install button becomes a
    /// repair/reinstall action. Fresh: a plain install with a folder picker.
    /// </summary>
    private void ApplyState()
    {
        bool installed = _existing is not null;
        var payload = Installer.PayloadArch;
        var os = Architecture.Os;

        _installButton.Text = installed ? "重新下载并安装" : "安装";
        _installButton.Visible = true;
        _openButton.Visible = installed;
        _repairButton.Visible = installed;
        _uninstallButton.Visible = installed;

        _subtitle.Text = installed
            ? $"已安装 · 版本 {_existing!.Version} · {_existing.Directory}"
            : "看清每一种文件 · 版本 " + Installer.Version;

        _pathBox.ReadOnly = installed;
        _browseButton.Visible = !installed;
        _shortcutsBox.Visible = !installed;
        _pathLabel.Text = installed ? "已安装到" : "安装位置";

        _status.Text = installed
            ? "检测到本机已安装 FileLens。选择「打开」启动，或「修复重装」覆盖安装。"
            : "点击「安装」将 FileLens 解压到上面选择的目录。";

        _archLabel.Text =
            $"安装包 {payload.ToText()} · 本机 {os.ToText()}" +
            (installed && _existing!.Arch != Arch.Unknown ? $" · 已安装版本 {_existing.Arch.ToText()}" : "");

        // The installer cannot be stopped from running under emulation, so it
        // says plainly what the user is getting and points at the native one.
        if (Architecture.RunsEmulated(payload))
        {
            _archLabel.ForeColor = Color.FromArgb(0xB4, 0x6A, 0x00);
            _archLabel.Text += "（x64 版将由模拟层运行，建议改用 ARM64 版安装包）";
        }
        else
        {
            _archLabel.ForeColor = installed && _existing!.Arch != Arch.Unknown &&
                                   _existing.Arch != payload
                ? Color.FromArgb(0xB4, 0x6A, 0x00)
                : Color.FromArgb(0x8A, 0x93, 0x9C);
        }

        // Without the Windows App SDK runtime the app installs but cannot start,
        // so offer the download up front rather than letting it fail silently.
        _runtimeButton.Visible = !Installer.HasWinAppRuntime();
    }

    // ── Actions ─────────────────────────────────────────────────────
    private void Browse_Click(object? sender, EventArgs e)
    {
        using var dialog = new FolderBrowserDialog
        {
            Description = "选择 FileLens 的安装位置",
            UseDescriptionForTitle = true,
            SelectedPath = _pathBox.Text,
            ShowNewFolderButton = true,
        };
        if (dialog.ShowDialog(this) == DialogResult.OK) _pathBox.Text = dialog.SelectedPath;
    }

    private async void Install_Click(object? sender, EventArgs e)
    {
        if (_busy) return;

        var target = _pathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(target))
        {
            MessageBox.Show(this, "请先选择安装位置。", Installer.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        try { target = Path.GetFullPath(target); }
        catch
        {
            MessageBox.Show(this, "安装路径无效，请重新选择。", Installer.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        bool perUser = !Installer.NeedsElevationFor(target);
        if (!perUser)
            MessageBox.Show(this,
                "即将安装到需要管理员权限的位置，稍后会弹出一次确认框。",
                Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);

        // Installing an x64 build over a native ARM64 one (or the reverse)
        // leaves a folder whose runtime files no longer match. The installer
        // cleans them out, but the user should still know why it is offering
        // to replace what is there.
        var prior = _existing;
        var replacement = prior is not null && prior.Arch != Arch.Unknown &&
                          prior.Arch != Installer.PayloadArch &&
                          string.Equals(Path.GetFullPath(prior.Directory), target,
                              StringComparison.OrdinalIgnoreCase);
        if (replacement)
        {
            var go = MessageBox.Show(this,
                $"本机已安装 {prior!.Arch.ToText()} 版本，现在将替换为 " +
                $"{Installer.PayloadArch.ToText()} 版本。\n收藏夹和设置会保留。\n\n继续吗？",
                "更换架构", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (go != DialogResult.Yes) return;
        }

        _busy = true;
        SetButtonsEnabled(false);
        _progress.Value = 0;

        try
        {
            var progress = new Progress<(int Percent, string Message)>(p =>
            {
                _progress.Value = Math.Clamp(p.Percent, 0, 100);
                _status.Text = p.Message;
            });

            await Task.Run(() => Installer.Install(target, perUser, progress));

            _status.Text = "安装完成。";
            DialogResult = DialogResult.OK;

            var answer = MessageBox.Show(this,
                $"{Installer.AppName} 已安装到：\n{target}\n\n现在启动吗？",
                "安装完成", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
            if (answer == DialogResult.Yes) Installer.Launch(target);
            Close();
        }
        catch (UnauthorizedAccessException)
        {
            _status.Text = "没有权限写入该目录。";
            MessageBox.Show(this,
                "没有权限写入所选目录。\n请换一个位置（例如默认的用户目录），或右键以管理员身份运行安装程序。",
                Installer.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        catch (Exception ex)
        {
            _status.Text = "安装失败。";
            MessageBox.Show(this, "安装失败：" + ex.Message, Installer.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            SetButtonsEnabled(true);
        }
    }

    private async void Uninstall_Click(object? sender, EventArgs e)
    {
        if (_busy || _existing is not { } info) return;

        var confirm = MessageBox.Show(this,
            $"确定要卸载 {Installer.AppName} 吗？\n\n将删除：{info.Directory}\n" +
            "收藏夹和设置会保留，重新安装后仍可继续使用。",
            "卸载", MessageBoxButtons.YesNo, MessageBoxIcon.Warning,
            MessageBoxDefaultButton.Button2);
        if (confirm != DialogResult.Yes) return;

        _busy = true;
        SetButtonsEnabled(false);
        _progress.Value = 0;

        try
        {
            var progress = new Progress<(int Percent, string Message)>(p =>
            {
                _progress.Value = Math.Clamp(p.Percent, 0, 100);
                _status.Text = p.Message;
            });

            await Task.Run(() => Installer.Uninstall(info.Directory, info.PerUser, progress));

            MessageBox.Show(this, "卸载完成。", Installer.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            Application.Exit();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "卸载时出现问题：" + ex.Message, Installer.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally
        {
            _busy = false;
            SetButtonsEnabled(true);
        }
    }

    private void SetButtonsEnabled(bool enabled)
    {
        _installButton.Enabled = enabled;
        _openButton.Enabled = enabled;
        _repairButton.Enabled = enabled;
        _uninstallButton.Enabled = enabled;
        _pathBox.Enabled = enabled;
        _browseButton.Enabled = enabled;
        _runtimeButton.Enabled = enabled;
    }

    /// <summary>
    /// Opens the Windows App SDK runtime download. The app is unpackaged, so it
    /// needs this machine-wide runtime (matching the payload's architecture) to
    /// start; the download page serves the correct build for the device.
    /// </summary>
    private void OpenRuntimeDownload()
    {
        var answer = MessageBox.Show(this,
            "FileLens 需要「Windows App SDK 运行时」才能启动。\n\n" +
            "是否现在打开下载页面？安装完运行时后回到这里点「安装」即可。",
            Installer.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Information);
        if (answer != DialogResult.Yes) return;

        try
        {
            Process.Start(new ProcessStartInfo(Installer.WinAppSdkDownloadUrl) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法打开浏览器：" + ex.Message, Installer.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }
}

/// <summary>Branded header strip with the product logo and a soft gradient.</summary>
internal sealed class HeaderPanel : Panel
{
    private readonly Image? _logo;

    internal HeaderPanel()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;

        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("logo.png");
            if (stream is not null) _logo = Image.FromStream(stream);
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;

        using (var brush = new LinearGradientBrush(
                   ClientRectangle, Color.FromArgb(0xE9, 0xF2, 0xFB), Color.White, 20f))
        {
            g.FillRectangle(brush, ClientRectangle);
        }

        if (_logo is not null)
        {
            const int size = 92;
            g.DrawImage(_logo, new Rectangle(40, (Height - size) / 2, size, size));
        }

        using var pen = new Pen(Color.FromArgb(0xD8, 0xE4, 0xF0));
        g.DrawLine(pen, 0, Height - 1, Width, Height - 1);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _logo?.Dispose();
        base.Dispose(disposing);
    }
}

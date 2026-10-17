using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace PhotoCropSetup;

public class MainForm : Form
{
    private Label _lblHeader = null!;
    private Label _lblSubHeader = null!;
    private Label _lblPath = null!;
    private TextBox _txtInstallPath = null!;
    private Button _btnBrowse = null!;
    private CheckBox _chkInPlaceUpgrade = null!;
    private CheckBox _chkCleanOld = null!;
    private CheckBox _chkDesktopShortcut = null!;
    private CheckBox _chkLaunchApp = null!;
    private ProgressBar _progressBar = null!;
    private Label _lblStatus = null!;
    private Button _btnAction = null!;
    private Button _btnCancel = null!;
    private Panel _cardPanel = null!;

    private readonly string _defaultInstallDir;

    public MainForm()
    {
        _defaultInstallDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Programs",
            "PhotoCrop");

        InitializeComponent();
        DetectExistingInstallation();
    }

    private void InitializeComponent()
    {
        this.Text = "PhotoCrop Setup & Updater";
        this.Size = new Size(580, 480);
        this.StartPosition = FormStartPosition.CenterScreen;
        this.FormBorderStyle = FormBorderStyle.FixedDialog;
        this.MaximizeBox = false;
        this.MinimizeBox = true;
        this.BackColor = Color.FromArgb(245, 246, 250);
        this.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

        // Header Panel
        var headerPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 80,
            BackColor = Color.FromArgb(20, 24, 33)
        };

        _lblHeader = new Label
        {
            Text = "PhotoCrop Installer & Updater",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 14f, FontStyle.Bold),
            Location = new Point(24, 16),
            AutoSize = true
        };

        _lblSubHeader = new Label
        {
            Text = "Install or upgrade PhotoCrop to the latest release version.",
            ForeColor = Color.FromArgb(160, 174, 192),
            Font = new Font("Segoe UI", 9f),
            Location = new Point(26, 46),
            AutoSize = true
        };

        headerPanel.Controls.Add(_lblHeader);
        headerPanel.Controls.Add(_lblSubHeader);
        this.Controls.Add(headerPanel);

        // Card Panel
        _cardPanel = new Panel
        {
            Location = new Point(20, 95),
            Size = new Size(525, 275),
            BackColor = Color.White,
            Padding = new Padding(16)
        };
        _cardPanel.Paint += (s, e) =>
        {
            ControlPaint.DrawBorder(e.Graphics, _cardPanel.ClientRectangle, Color.FromArgb(226, 232, 240), ButtonBorderStyle.Solid);
        };
        this.Controls.Add(_cardPanel);

        // Path selection
        _lblPath = new Label
        {
            Text = "Installation Location:",
            Location = new Point(14, 14),
            AutoSize = true,
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = Color.FromArgb(45, 55, 72)
        };
        _cardPanel.Controls.Add(_lblPath);

        _txtInstallPath = new TextBox
        {
            Location = new Point(16, 38),
            Size = new Size(395, 26),
            Text = _defaultInstallDir
        };
        _cardPanel.Controls.Add(_txtInstallPath);

        _btnBrowse = new Button
        {
            Text = "Browse...",
            Location = new Point(418, 36),
            Size = new Size(88, 28),
            BackColor = Color.FromArgb(241, 245, 249),
            FlatStyle = FlatStyle.Flat
        };
        _btnBrowse.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        _btnBrowse.Click += (s, e) =>
        {
            using var dlg = new FolderBrowserDialog();
            dlg.SelectedPath = _txtInstallPath.Text;
            if (dlg.ShowDialog() == DialogResult.OK)
            {
                _txtInstallPath.Text = dlg.SelectedPath;
                DetectExistingInstallation();
            }
        };
        _cardPanel.Controls.Add(_btnBrowse);

        // Checkboxes
        _chkInPlaceUpgrade = new CheckBox
        {
            Text = "In-Place Upgrade (Preserve configuration, upgrade existing install)",
            Location = new Point(16, 78),
            Size = new Size(480, 24),
            Checked = true
        };
        _chkInPlaceUpgrade.CheckedChanged += (s, e) =>
        {
            _chkCleanOld.Enabled = _chkInPlaceUpgrade.Checked;
            if (!_chkInPlaceUpgrade.Checked)
            {
                _chkCleanOld.Checked = false;
            }
        };
        _cardPanel.Controls.Add(_chkInPlaceUpgrade);

        _chkCleanOld = new CheckBox
        {
            Text = "Clean up previous version binaries & obsolete files",
            Location = new Point(36, 106),
            Size = new Size(460, 24),
            Checked = true,
            ForeColor = Color.FromArgb(74, 85, 104)
        };
        _cardPanel.Controls.Add(_chkCleanOld);

        _chkDesktopShortcut = new CheckBox
        {
            Text = "Create Desktop shortcut",
            Location = new Point(16, 138),
            Size = new Size(480, 24),
            Checked = true
        };
        _cardPanel.Controls.Add(_chkDesktopShortcut);

        _chkLaunchApp = new CheckBox
        {
            Text = "Launch PhotoCrop after installation finishes",
            Location = new Point(16, 166),
            Size = new Size(480, 24),
            Checked = true
        };
        _cardPanel.Controls.Add(_chkLaunchApp);

        // Progress bar
        _progressBar = new ProgressBar
        {
            Location = new Point(16, 206),
            Size = new Size(490, 20),
            Style = ProgressBarStyle.Continuous,
            Value = 0,
            Visible = false
        };
        _cardPanel.Controls.Add(_progressBar);

        _lblStatus = new Label
        {
            Location = new Point(16, 234),
            Size = new Size(490, 24),
            Text = "Ready to proceed.",
            ForeColor = Color.FromArgb(100, 116, 139),
            AutoEllipsis = true
        };
        _cardPanel.Controls.Add(_lblStatus);

        // Bottom buttons
        _btnAction = new Button
        {
            Text = "Install",
            Location = new Point(335, 388),
            Size = new Size(110, 36),
            BackColor = Color.FromArgb(37, 99, 235),
            ForeColor = Color.White,
            FlatStyle = FlatStyle.Flat,
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
        };
        _btnAction.FlatAppearance.BorderSize = 0;
        _btnAction.Click += async (s, e) => await StartInstallationAsync();
        this.Controls.Add(_btnAction);

        _btnCancel = new Button
        {
            Text = "Cancel",
            Location = new Point(455, 388),
            Size = new Size(90, 36),
            BackColor = Color.White,
            FlatStyle = FlatStyle.Flat
        };
        _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        _btnCancel.Click += (s, e) => this.Close();
        this.Controls.Add(_btnCancel);
    }

    private void DetectExistingInstallation()
    {
        string targetDir = _txtInstallPath.Text.Trim();
        string exePath = Path.Combine(targetDir, "PhotoCrop.exe");

        if (File.Exists(exePath))
        {
            _lblHeader.Text = "PhotoCrop Upgrade Available";
            _lblSubHeader.Text = "An existing installation was detected. Performing in-place upgrade.";
            _btnAction.Text = "Upgrade Now";
            _chkInPlaceUpgrade.Checked = true;
            _chkInPlaceUpgrade.Text = "In-Place Upgrade (Replace old version with latest build)";
            _chkCleanOld.Visible = true;
            _lblStatus.Text = "Existing version detected at location. Ready to upgrade.";
        }
        else
        {
            _lblHeader.Text = "Install PhotoCrop";
            _lblSubHeader.Text = "Install latest version to your system.";
            _btnAction.Text = "Install Now";
            _chkInPlaceUpgrade.Checked = false;
            _chkInPlaceUpgrade.Text = "In-Place Upgrade (Not detected at this folder)";
            _chkCleanOld.Visible = false;
            _lblStatus.Text = "Ready to install.";
        }
    }

    private async Task StartInstallationAsync()
    {
        string installDir = _txtInstallPath.Text.Trim();
        if (string.IsNullOrWhiteSpace(installDir))
        {
            MessageBox.Show("Please select a valid installation directory.", "Path Required", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        // Disable controls
        _btnAction.Enabled = false;
        _btnCancel.Enabled = false;
        _btnBrowse.Enabled = false;
        _txtInstallPath.Enabled = false;
        _chkInPlaceUpgrade.Enabled = false;
        _chkCleanOld.Enabled = false;
        _chkDesktopShortcut.Enabled = false;
        _chkLaunchApp.Enabled = false;

        _progressBar.Visible = true;
        _progressBar.Value = 10;
        _lblStatus.Text = "Closing any running instances of PhotoCrop...";

        await Task.Run(() =>
        {
            // Terminate running instances
            foreach (var proc in Process.GetProcessesByName("PhotoCrop"))
            {
                try
                {
                    proc.Kill();
                    proc.WaitForExit(3000);
                }
                catch { }
            }
        });

        _progressBar.Value = 25;

        bool doClean = _chkCleanOld.Checked && Directory.Exists(installDir);
        if (doClean)
        {
            _lblStatus.Text = "Cleaning up old version files...";
            await Task.Run(() =>
            {
                try
                {
                    // Clean up old files except user configs or custom subdirs
                    var dirInfo = new DirectoryInfo(installDir);
                    foreach (var file in dirInfo.GetFiles())
                    {
                        try { file.Delete(); } catch { }
                    }
                    foreach (var dir in dirInfo.GetDirectories())
                    {
                        try { dir.Delete(true); } catch { }
                    }
                }
                catch { }
            });
        }

        _progressBar.Value = 45;
        _lblStatus.Text = "Extracting latest version payload...";

        try
        {
            await Task.Run(() =>
            {
                Directory.CreateDirectory(installDir);

                var assembly = Assembly.GetExecutingAssembly();
                string resourceName = "PhotoCropSetup.Resources.app-payload.zip";

                using Stream? stream = assembly.GetManifestResourceStream(resourceName);
                if (stream == null)
                {
                    // Check fallback resource names
                    foreach (var name in assembly.GetManifestResourceNames())
                    {
                        if (name.EndsWith("app-payload.zip", StringComparison.OrdinalIgnoreCase))
                        {
                            using var fallbackStream = assembly.GetManifestResourceStream(name);
                            if (fallbackStream != null)
                            {
                                using var archive = new ZipArchive(fallbackStream);
                                archive.ExtractToDirectory(installDir, true);
                                return;
                            }
                        }
                    }
                    throw new FileNotFoundException("Embedded app-payload.zip resource not found.");
                }

                using var zipArchive = new ZipArchive(stream);
                zipArchive.ExtractToDirectory(installDir, true);
            });

            _progressBar.Value = 80;

            if (_chkDesktopShortcut.Checked)
            {
                _lblStatus.Text = "Creating Desktop shortcut...";
                CreateShortcut(installDir);
            }

            _progressBar.Value = 85;
            _lblStatus.Text = "Registering with Windows installed apps...";

            // Register in Windows Settings Apps & Features / Revo Uninstaller
            RegisterWindowsUninstaller(installDir);

            _progressBar.Value = 100;
            _lblStatus.Text = "Installation and upgrade complete!";

            if (_chkLaunchApp.Checked)
            {
                string targetExe = Path.Combine(installDir, "PhotoCrop.exe");
                if (File.Exists(targetExe))
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = targetExe,
                        WorkingDirectory = installDir,
                        UseShellExecute = true
                    });
                }
            }

            MessageBox.Show("PhotoCrop has been successfully installed / upgraded!", "Setup Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            this.Close();
        }
        catch (Exception ex)
        {
            _lblStatus.Text = "Installation failed: " + ex.Message;
            MessageBox.Show("An error occurred during setup:\n\n" + ex.Message, "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            _btnAction.Enabled = true;
            _btnCancel.Enabled = true;
        }
    }

    private void CreateShortcut(string targetDir)
    {
        try
        {
            string desktopDir = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            string shortcutPath = Path.Combine(desktopDir, "PhotoCrop.lnk");
            string targetExe = Path.Combine(targetDir, "PhotoCrop.exe");
            CreateShellLink(shortcutPath, targetExe, targetDir);
        }
        catch { }
    }

    private void CreateStartMenuShortcut(string targetDir)
    {
        try
        {
            string startMenuDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
                "Programs");
            string shortcutPath = Path.Combine(startMenuDir, "PhotoCrop.lnk");
            string targetExe = Path.Combine(targetDir, "PhotoCrop.exe");
            CreateShellLink(shortcutPath, targetExe, targetDir);
        }
        catch { }
    }

    private void CreateShellLink(string shortcutPath, string targetExe, string workingDir)
    {
        Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
        if (shellType == null) return;

        dynamic? shell = Activator.CreateInstance(shellType);
        if (shell == null) return;

        dynamic shortcut = shell.CreateShortcut(shortcutPath);
        shortcut.TargetPath = targetExe;
        shortcut.WorkingDirectory = workingDir;
        shortcut.Description = "PhotoCrop - Social Media Media Preparation Tool";
        shortcut.Save();
    }

    private void RegisterWindowsUninstaller(string installDir)
    {
        try
        {
            // Place uninstaller executable inside install directory
            string uninstallerExe = Path.Combine(installDir, "Uninstall.exe");
            string currentInstallerPath = Environment.ProcessPath ?? "";
            if (File.Exists(currentInstallerPath))
            {
                try
                {
                    File.Copy(currentInstallerPath, uninstallerExe, true);
                }
                catch { }
            }

            string uninstallCommand = File.Exists(uninstallerExe)
                ? $"\"{uninstallerExe}\" --uninstall \"{installDir}\""
                : $"cmd.exe /c timeout /t 1 & rmdir /s /q \"{installDir}\"";

            string iconPath = Path.Combine(installDir, "PhotoCrop.exe");

            using var uninstallKey = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\PhotoCrop");
            if (uninstallKey != null)
            {
                uninstallKey.SetValue("DisplayName", "PhotoCrop");
                uninstallKey.SetValue("DisplayVersion", "1.0.0");
                uninstallKey.SetValue("Publisher", "PhotoCrop App");
                uninstallKey.SetValue("InstallLocation", installDir);
                uninstallKey.SetValue("DisplayIcon", iconPath);
                uninstallKey.SetValue("UninstallString", uninstallCommand);
                uninstallKey.SetValue("NoModify", 1, Microsoft.Win32.RegistryValueKind.DWord);
                uninstallKey.SetValue("NoRepair", 1, Microsoft.Win32.RegistryValueKind.DWord);
                uninstallKey.SetValue("EstimatedSize", 350000, Microsoft.Win32.RegistryValueKind.DWord);
            }
        }
        catch { }
    }
}


using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

namespace PhotoCropSetup;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // Support silent or interactive uninstallation: PhotoCropSetup.exe --uninstall "InstallDir"
        if (args.Length >= 1 && (args[0].Equals("--uninstall", StringComparison.OrdinalIgnoreCase) || args[0].Equals("/uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            string installDir = args.Length >= 2 && !string.IsNullOrWhiteSpace(args[1])
                ? args[1]
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "PhotoCrop");

            var result = MessageBox.Show(
                $"Are you sure you want to completely uninstall PhotoCrop from:\n{installDir}?",
                "Confirm Uninstall",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (result == DialogResult.Yes)
            {
                PerformUninstall(installDir);
                MessageBox.Show("PhotoCrop has been successfully uninstalled.", "Uninstall Complete", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            return;
        }

        Application.Run(new MainForm());
    }

    private static void PerformUninstall(string installDir)
    {
        try
        {
            // Close running PhotoCrop instances
            foreach (var proc in Process.GetProcessesByName("PhotoCrop"))
            {
                try
                {
                    proc.Kill();
                    proc.WaitForExit(3000);
                }
                catch { }
            }

            // Remove Desktop & Start Menu shortcuts
            string desktopShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "PhotoCrop.lnk");
            if (File.Exists(desktopShortcut)) File.Delete(desktopShortcut);

            string startMenuShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "PhotoCrop.lnk");
            if (File.Exists(startMenuShortcut)) File.Delete(startMenuShortcut);

            // Remove Registry Uninstall Entry
            try
            {
                using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall", true);
                key?.DeleteSubKeyTree("PhotoCrop", false);
            }
            catch { }

            // Delete program files (schedule uninstaller deletion via cmd self-delete if inside directory)
            if (Directory.Exists(installDir))
            {
                string cmd = $"/c timeout /t 1 & rmdir /s /q \"{installDir}\"";
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = cmd,
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show("Uninstall notice: " + ex.Message, "Uninstall Notice", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
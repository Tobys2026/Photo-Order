using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;

namespace SocialPrepTool;

public partial class App : Application
{
    private Window? m_window;
    public static MainWindow? MainWindow { get; private set; }

    // Per-user and always writable, wherever the app is installed.
    private static readonly string LogFilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PhotoCrop", "crash.log");

    public App()
    {
        InitializeComponent();

        AppDomain.CurrentDomain.UnhandledException += (s, e) => LogError("Unhandled exception", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (s, e) => LogError("Unobserved task exception", e.Exception);
        UnhandledException += (s, e) => LogError($"XAML unhandled exception: {e.Message}", e.Exception);
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        m_window = new MainWindow();
        MainWindow = (MainWindow)m_window;
        m_window.Activate();

        _ = Task.Run(DeleteLegacyImportCache);
    }

    /// <summary>Appends to the log rather than overwriting it, so earlier failures aren't lost.</summary>
    public static void LogError(string context, Exception? ex)
    {
        Debug.WriteLine($"{context}: {ex}");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(LogFilePath)!);
            File.AppendAllText(LogFilePath, $"[{DateTime.Now:O}] {context}{Environment.NewLine}{ex}{Environment.NewLine}{Environment.NewLine}");
        }
        catch
        {
            // Logging must never throw.
        }
    }

    // Older versions copied every imported photo here and never removed them. Photos now load from their
    // original location, so the folder only holds stale copies.
    private static void DeleteLegacyImportCache()
    {
        try
        {
            string legacyCache = Path.Combine(Path.GetTempPath(), "SocialPrepTool", "BaselineCache");
            if (Directory.Exists(legacyCache))
            {
                Directory.Delete(legacyCache, recursive: true);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Couldn't delete legacy import cache: {ex.Message}");
        }
    }
}

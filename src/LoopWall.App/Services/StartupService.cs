using Microsoft.Win32;
using System.IO;

namespace LoopWall.App.Services;

/// <summary>Manages the per-user Windows startup entry for LoopWall.</summary>
public sealed class StartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LoopWall";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath);
        if (key is null)
            throw new InvalidOperationException("Windows did not allow access to the current-user startup settings.");

        if (!enabled)
        {
            key.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }

        var outputExecutable = Path.Combine(AppContext.BaseDirectory, "LoopWall.exe");
        var executable = File.Exists(outputExecutable) ? outputExecutable : Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(executable))
            throw new InvalidOperationException("Could not determine the LoopWall executable path.");

        key.SetValue(ValueName, $"\"{executable}\"");
    }
}

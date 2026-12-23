using System.Diagnostics;

namespace VaultTube.Desktop.Services;

internal static class PlatformLauncher
{
    /// <summary>Opens a folder in the system file manager. Failures are ignored.</summary>
    public static void OpenFolder(string path)
    {
        try
        {
            var psi = new ProcessStartInfo { UseShellExecute = false };

            if (OperatingSystem.IsWindows())
                psi.FileName = "explorer.exe";
            else if (OperatingSystem.IsMacOS())
                psi.FileName = "open";
            else
                psi.FileName = "xdg-open";

            psi.ArgumentList.Add(path);
            Process.Start(psi)?.Dispose();
        }
        catch (Exception)
        {
            // No file manager available: nothing useful to do.
        }
    }
}

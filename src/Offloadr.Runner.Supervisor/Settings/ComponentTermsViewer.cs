using System.ComponentModel;
using System.Diagnostics;

namespace Offloadr.Runner.Supervisor.Settings;

public static class ComponentTermsViewer
{
    public static bool TryOpen(string file) => TryOpen(file, info =>
    {
        using var viewer = Process.Start(info);
        // Shell activation can reuse an existing viewer without returning a process.
        return info.UseShellExecute || viewer is not null;
    });

    internal static bool TryOpen(string file, Func<ProcessStartInfo, bool> start)
    {
        var notepad = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"))
        {
            UseShellExecute = false,
            ArgumentList = { file }
        };
        // Notepad is optional. Fall back to the user's registered text viewer.
        foreach (var viewer in new[] { notepad, new ProcessStartInfo(file) { UseShellExecute = true } })
        {
            try
            {
                if (start(viewer))
                    return true;
            }
            catch (Win32Exception)
            {
                // A missing viewer or association must not be reported as a missing terms file.
            }
        }

        return false;
    }
}

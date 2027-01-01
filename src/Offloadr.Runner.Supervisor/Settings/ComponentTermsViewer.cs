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
        // Try the registered text viewer only if Windows cannot start Notepad.
        return TryStart(notepad) || TryStart(new ProcessStartInfo(file) { UseShellExecute = true });

        bool TryStart(ProcessStartInfo viewer)
        {
            try
            {
                return start(viewer);
            }
            catch (Win32Exception)
            {
                // A missing viewer or association is not a missing terms file.
                return false;
            }
        }
    }
}

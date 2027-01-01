using System.Runtime.InteropServices;

namespace Offloadr.Runner.Desktop.WinUI;

internal static class ComponentTermsDialog
{
    public static bool Accept()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "notices", "windows", "Component-terms.txt");
        try
        {
            return ComponentAgreement.EnsureAccepted(MauiProgram.Paths().Data, file, ComponentTermsPrompt.Show);
        }
        catch (InvalidDataException)
        {
            MessageBox(IntPtr.Zero, "The component terms are invalid or changed during review. " +
                "Restart the app to review the installed terms.", "Offloadr Runner", 0x30);
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox(IntPtr.Zero, "Could not display the component terms or save your choice. " +
                "Check the installation and your data folder, then try again.", "Offloadr Runner", 0x10);
            return false;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}

using System.Runtime.InteropServices;

namespace Offloadr.Runner.Desktop.WinUI;

internal static class ComponentTermsDialog
{
    private const uint YesNoCancel = 0x03;
    private const uint YesNo = 0x04;
    private const uint DefaultNo = 0x100;
    private const int Yes = 6;
    private const int No = 7;

    public static bool Accept()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "notices", "windows", "Component-terms.txt");
        try
        {
            return ComponentAgreement.EnsureAccepted(MauiProgram.Paths().Data, file, () => Ask(file));
        }
        catch (InvalidDataException)
        {
            MessageBox(IntPtr.Zero, "The component terms are empty or changed during review. " +
                "Restart the app to review the installed terms.", "Offloadr Runner", 0x30);
            return false;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            MessageBox(IntPtr.Zero, "Could not read the component terms or save your choice. " +
                "Check the installation and your data folder, then try again.", "Offloadr Runner", 0x10);
            return false;
        }
    }

    private static bool Ask(string file)
    {
        // A request to view the terms is separate from the decision to agree.
        const string title = "Offloadr Runner — component terms";
        const string exitNotice = "Exiting closes this app. A container left running by an update can continue without the tray icon. " +
            "To stop it, end your session and stop offloadr-runner in Docker Desktop or Podman Desktop.";
        while (true)
        {
            int review = MessageBox(IntPtr.Zero,
                "This app includes proprietary Microsoft software and uses GPU containers with NVIDIA software.\n\n" +
                "Open the component terms in Notepad or your default text viewer?\n\n" + file + "\n\n" +
                "Choose No to continue to the agreement question, or Cancel to exit without agreeing.\n\n" +
                exitNotice, title, YesNoCancel);
            if (review == No)
                break;
            if (review != Yes)
                return false;
            // Try Notepad and then the registered text viewer. If neither is
            // available the user can still read the file and return to the prompt.
            if (ComponentTermsViewer.TryOpen(file))
                break;
            MessageBox(IntPtr.Zero, "Windows could not open a text viewer. You can read the terms with another editor at:\n\n" +
                file + "\n\nChoose OK to return to the prompt.", title, 0x30);
        }

        return MessageBox(IntPtr.Zero,
            "Do you agree to the component terms for the Microsoft software in this app and the NVIDIA software in its GPU containers?\n\n" +
            "These terms preserve your open-source rights. Choose No to exit without agreeing.\n\n" + exitNotice,
            title, YesNo | DefaultNo) == Yes;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}

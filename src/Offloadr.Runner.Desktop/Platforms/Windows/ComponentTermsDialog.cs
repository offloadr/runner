using System.Diagnostics;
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
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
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
        int review = MessageBox(IntPtr.Zero,
            "This app includes proprietary Microsoft software and uses GPU containers with NVIDIA software.\n\n" +
            "Open the component terms in Notepad before deciding? You can also find them in the install folder under notices\\windows.\n\n" +
            "Choose Cancel to exit without agreeing.", title, YesNoCancel);
        if (review == Yes)
        {
            using var editor = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"))
            {
                UseShellExecute = false,
                ArgumentList = { file }
            });
            if (editor is null)
                return false;
        }
        else if (review != No)
        {
            return false;
        }

        return MessageBox(IntPtr.Zero,
            "Do you agree to the component terms for the Microsoft software in this app and the NVIDIA software in its GPU containers?\n\n" +
            "These terms preserve your open-source rights. Choose No to exit without agreeing.",
            title, YesNo | DefaultNo) == Yes;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);
}

using System.Runtime.InteropServices;
using System.Text;

namespace Offloadr.Runner.Desktop.WinUI;

/// <summary>A modal Windows dialog that runs before WinUI or the supervisor starts.</summary>
internal static class ComponentTermsDialog
{
    private const int IdOk = 1;
    private const int IdCancel = 2;
    private const int IdTerms = 100;
    private const uint WmInitDialog = 0x0110;
    private const uint WmCommand = 0x0111;
    private const uint WmClose = 0x0010;
    private const uint WmCtlColorStatic = 0x0138;

    public static bool Accept()
    {
        var file = Path.Combine(AppContext.BaseDirectory, "notices", "windows", "Component-terms.txt");
        try
        {
            return ComponentAgreement.EnsureAccepted(MauiProgram.Paths().Data, file, Show);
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

    private static bool Show(string text)
    {
        // A multiline Windows EDIT expects CRLF. Load it after creating the
        // controls so the full license does not have to fit in the template.
        string display = text.ReplaceLineEndings("\r\n");
        nint OnMessage(nint dialog, uint message, nuint wParam, nint lParam)
        {
            // Read-only edits inherit the gray dialog face. Use the standard
            // document colors, including the user's high-contrast palette.
            if (message == WmCtlColorStatic && lParam == GetDlgItem(dialog, IdTerms))
            {
                const int window = 5, windowText = 8;
                SetBkColor((nint)wParam, GetSysColor(window));
                SetTextColor((nint)wParam, GetSysColor(windowText));
                return GetSysColorBrush(window);
            }

            if (message == WmInitDialog)
            {
                if (!SetDlgItemText(dialog, IdTerms, display) ||
                    GetWindowTextLength(GetDlgItem(dialog, IdTerms)) != display.Length)
                {
                    EndDialog(dialog, -1);
                }
                return 1;
            }

            // The dialog manager maps Enter to the default button and Escape to IDCANCEL.
            if (message == WmCommand && wParam is IdOk or IdCancel)
            {
                EndDialog(dialog, (nint)wParam);
                return 1;
            }
            if (message == WmClose)
            {
                EndDialog(dialog, IdCancel);
                return 1;
            }
            return 0;
        }

        nint result = DialogBoxIndirectParam(0, Template(), 0, OnMessage, 0);
        if (result != IdOk && result != IdCancel)
            throw new IOException("Windows could not display the full component terms.");
        return result == IdOk;
    }

    // Standard DLGTEMPLATE, in font-relative dialog units. Use the built-in
    // controls so this also works before the app's WebView is available.
    private static byte[] Template()
    {
        const uint caption = 0x00C00000, systemMenu = 0x00080000, modalFrame = 0x80, setFont = 0x40, center = 0x800;
        const uint child = 0x40000000, visible = 0x10000000, tabStop = 0x10000, verticalScroll = 0x200000;
        const uint defaultButton = 1, multiLine = 4, autoScroll = 0x40, readOnly = 0x800, border = 0x800000;
        const ushort button = 0x80, edit = 0x81;
        // This unowned startup dialog is centered on the primary work area.
        // Leave room for the frame and title at the system DPI. Two logical
        // pixels per dialog unit is a conservative allowance for 9pt Segoe UI.
        const uint getWorkArea = 0x0030;
        if (!SystemParametersInfo(getWorkArea, 0, out var work, 0))
            throw new IOException("Windows could not determine the available screen space.");
        int dpi = (int)GetDpiForSystem();
        int availableWidth = ((work.Right - work.Left) * 96 / dpi - 32) / 2;
        int availableHeight = ((work.Bottom - work.Top) * 96 / dpi - 56) / 2;
        // On very small work areas, keep one readable line above the
        // buttons and give the rest of the space to the scrollable pane.
        bool compact = availableHeight < 52 || availableWidth < 128;
        int margin = compact ? 2 : availableHeight < 110 || availableWidth < 200 ? 5 : 10;
        int buttonWidth = compact ? 48 : 56;
        int buttonHeight = compact ? 14 : 17;
        int gap = compact ? 4 : 6;
        int width = Math.Clamp(availableWidth, 2 * (buttonWidth + margin) + gap, 388);
        int height = Math.Clamp(availableHeight, buttonHeight + 3 * margin + (compact ? 12 : 20), 238);
        int buttonTop = height - margin - buttonHeight;
        int quitLeft = width - margin - buttonWidth;

        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);

        writer.Write(caption | systemMenu | modalFrame | setFont | center);
        writer.Write(0); // Extended style
        writer.Write((ushort)3); // Controls
        Bounds(0, 0, width, height);
        writer.Write(0); // No menu, default dialog class
        Text("Offloadr Runner — Component terms");
        writer.Write((ushort)9);
        Text("Segoe UI");

        // The first tab stop gets initial focus.
        Control(button, IdOk, tabStop | defaultButton, quitLeft - gap - buttonWidth, buttonTop, buttonWidth, buttonHeight, "&Accept");
        Control(button, IdCancel, tabStop, quitLeft, buttonTop, buttonWidth, buttonHeight, "&Quit");
        Control(edit, IdTerms, tabStop | border | verticalScroll | multiLine | autoScroll | readOnly,
            margin, margin, width - 2 * margin, buttonTop - 2 * margin, "");
        return buffer.ToArray();

        void Control(ushort type, ushort id, uint style, int x, int y, int width, int height, string title)
        {
            // Each DLGITEMTEMPLATE starts on a DWORD boundary.
            if (buffer.Position % 4 != 0)
                writer.Write((ushort)0);
            writer.Write(child | visible | style);
            writer.Write(0);
            Bounds(x, y, width, height);
            writer.Write(id);
            writer.Write(ushort.MaxValue); // Predefined class ordinal follows
            writer.Write(type);
            Text(title);
            writer.Write((ushort)0); // No creation data
        }

        void Bounds(int x, int y, int width, int height)
        {
            writer.Write((short)x);
            writer.Write((short)y);
            writer.Write((short)width);
            writer.Write((short)height);
        }

        void Text(string value)
        {
            writer.Write(Encoding.Unicode.GetBytes(value));
            writer.Write((ushort)0);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int MessageBox(IntPtr owner, string text, string caption, uint type);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SystemParametersInfo(uint action, uint parameter, out Rect area, uint flags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern uint GetSysColor(int index);

    [DllImport("user32.dll")]
    private static extern nint GetSysColorBrush(int index);

    [DllImport("gdi32.dll")]
    private static extern uint SetBkColor(nint dc, uint color);

    [DllImport("gdi32.dll")]
    private static extern uint SetTextColor(nint dc, uint color);

    private delegate nint DialogProc(nint dialog, uint message, nuint wParam, nint lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint DialogBoxIndirectParam(nint instance, byte[] template, nint owner, DialogProc proc, nint data);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetDlgItemText(nint dialog, int id, string text);

    [DllImport("user32.dll")]
    private static extern nint GetDlgItem(nint dialog, int id);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowTextLength(nint window);

    [DllImport("user32.dll")]
    private static extern bool EndDialog(nint dialog, nint result);
}

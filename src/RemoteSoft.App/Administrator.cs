using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RemoteSoft.App;

/// <summary>
/// Windows lets only administrator programs send input to installers and other administrator windows. The
/// person at this PC can restart RemoteSoft that way, and Windows asks them first.
/// </summary>
public static class Administrator
{
    public const string RestartArgument = "--restart";

    public static bool IsActive => Environment.IsPrivilegedProcess;

    /// <summary>Starts a second copy as administrator. Returns false when the person said no.</summary>
    public static bool TryStart()
    {
        try
        {
            Process.Start(new ProcessStartInfo(Environment.ProcessPath!, RestartArgument)
            {
                UseShellExecute = true,
                Verb = "runas",
            })?.Dispose();
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// True while Windows shows a permission prompt or the lock screen. These are on a separate, protected
    /// desktop that RemoteSoft can neither show nor control.
    /// </summary>
    public static bool IsPromptOpen()
    {
        var desktop = OpenInputDesktop(0, false, 1);
        if (desktop == 0)
        {
            return true;
        }

        CloseDesktop(desktop);
        return false;
    }

    [DllImport("user32.dll")]
    private static extern nint OpenInputDesktop(uint flags, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint access);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseDesktop(nint desktop);
}
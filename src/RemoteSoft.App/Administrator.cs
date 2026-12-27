using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RemoteSoft.App;

// Installers only accept input from programs that run as administrator.
public static class Administrator
{
    public const string RestartArgument = "--restart";

    public static bool IsActive => Environment.IsPrivilegedProcess;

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

    // UAC prompts and the lock screen are on a separate desktop that can't be captured.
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
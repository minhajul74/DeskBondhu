using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DeskBondhu.App;

// Installers only accept input from programs that run as administrator.
public static class Administrator
{
    public const string RestartArgument = "--restart";
    private const uint ReadObjects = 1;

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

    // UAC prompts and the lock screen use a separate desktop that this app cannot open or capture.
    public static bool IsPromptOpen()
    {
        var desktop = OpenInputDesktop(0, false, ReadObjects);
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

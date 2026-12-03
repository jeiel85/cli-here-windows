using System.Runtime.InteropServices;

namespace CliHere.Tests;

/// <summary>
/// Splits a command line exactly the way a Windows process (wt.exe, powershell.exe, CliHere.exe)
/// receives it, so tests check the parsed result instead of string shapes.
/// </summary>
internal static class CommandLineParser
{
    public static string[] Split(string arguments)
    {
        // The first token is parsed with program-name rules, so prepend a dummy executable.
        IntPtr argv = CommandLineToArgvW("x.exe " + arguments, out int count);
        if (argv == IntPtr.Zero)
        {
            throw new InvalidOperationException("CommandLineToArgvW failed.");
        }

        try
        {
            string[] result = new string[count - 1];
            for (int i = 1; i < count; i++)
            {
                result[i - 1] = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size)) ?? string.Empty;
            }

            return result;
        }
        finally
        {
            LocalFree(argv);
        }
    }

    [DllImport("shell32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CommandLineToArgvW(string lpCmdLine, out int pNumArgs);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);
}

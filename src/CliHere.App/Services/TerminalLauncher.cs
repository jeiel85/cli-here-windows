using System.Diagnostics;
using System.Text;
using CliHere.App.Models;

namespace CliHere.App.Services;

public sealed class TerminalLauncher : ITerminalLauncher
{
    private static readonly string[] PowerShellCommandExtensions = [".cmd", ".exe", ".bat", ".com"];

    public void Launch(TerminalMode terminalMode, bool runAsAdministrator, string workingDirectory, string command)
    {
        ProcessStartInfo processStartInfo = CreateStartInfo(terminalMode, runAsAdministrator, workingDirectory, command);

        try
        {
            Process.Start(processStartInfo);
        }
        catch (System.ComponentModel.Win32Exception ex) when (runAsAdministrator && ex.NativeErrorCode == 1223)
        {
            throw new OperationCanceledException("User canceled UAC prompt.", ex);
        }
    }

    internal static ProcessStartInfo CreateStartInfo(TerminalMode terminalMode, bool runAsAdministrator, string workingDirectory, string command)
    {
        bool useWindowsTerminal = terminalMode == TerminalMode.WindowsTerminal && IsWindowsTerminalAvailable();
        bool usePowerShell7 = terminalMode == TerminalMode.PowerShell7 && IsCommandAvailable("pwsh.exe");
        bool useCmd = terminalMode == TerminalMode.Cmd;
        bool useGitBash = terminalMode == TerminalMode.GitBash && IsGitBashAvailable();

        string fileName;
        string arguments;

        if (useWindowsTerminal)
        {
            string shellExecutable = usePowerShell7 ? "pwsh.exe" : "powershell.exe";
            string powerShellCommand = ResolvePowerShellCommand(command);
            fileName = "wt.exe";
            // wt.exe splits its argv on ';' even inside quoted arguments, so a folder or command
            // containing ';' would otherwise start an extra wt subcommand.
            arguments = $"-d {Quote(EscapeWindowsTerminalDelimiters(workingDirectory))} {shellExecutable} -ExecutionPolicy Bypass -NoExit -Command {Quote(EscapeWindowsTerminalDelimiters(powerShellCommand))}";
        }
        else if (useCmd)
        {
            fileName = "cmd.exe";
            arguments = $"/k cd /d \"{workingDirectory}\" && {ResolveCmdCommand(command)}";
        }
        else if (useGitBash)
        {
            string gitBashPath = FindGitBashPath() ?? "bash.exe";
            fileName = gitBashPath;
            arguments = $"--cd {Quote(workingDirectory)} -c {Quote(command)}";
        }
        else
        {
            string shellExecutable = usePowerShell7 ? "pwsh.exe" : "powershell.exe";
            string powerShellCommand = ResolvePowerShellCommand(command);
            fileName = shellExecutable;
            arguments = $"-ExecutionPolicy Bypass -NoExit -Command {Quote(powerShellCommand)}";
        }

        return new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            WorkingDirectory = workingDirectory,
            UseShellExecute = runAsAdministrator,
            Verb = runAsAdministrator ? "runas" : string.Empty,
        };
    }

    internal static bool IsGitBashAvailable() => FindGitBashPath() is not null;

    private static string? FindGitBashPath()
    {
        string[] candidates =
        [
            @"C:\Program Files\Git\bin\bash.exe",
            @"C:\Program Files (x86)\Git\bin\bash.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git", "bin", "bash.exe"),
        ];

        foreach (string candidate in candidates)
        {
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

    /// <summary>
    /// Quotes one argument using the Windows (CommandLineToArgvW / MSVC) rules: embedded quotes are
    /// escaped and backslashes are doubled only where they precede a quote, including the closing
    /// one. Without this a drive root such as <c>D:\</c> becomes <c>"D:\"</c>, which the callee parses
    /// as <c>D:"</c> plus whatever follows.
    /// </summary>
    internal static string Quote(string value)
    {
        StringBuilder builder = new(value.Length + 2);
        builder.Append('"');
        int pendingBackslashes = 0;
        foreach (char ch in value)
        {
            if (ch == '\\')
            {
                pendingBackslashes++;
                continue;
            }

            if (ch == '"')
            {
                builder.Append('\\', (pendingBackslashes * 2) + 1);
            }
            else
            {
                builder.Append('\\', pendingBackslashes);
            }

            builder.Append(ch);
            pendingBackslashes = 0;
        }

        builder.Append('\\', pendingBackslashes * 2);
        builder.Append('"');
        return builder.ToString();
    }

    /// <summary>
    /// wt.exe treats every ';' in its argv as a subcommand delimiter (even inside quotes) and
    /// turns each "\;" back into ";", so every literal ';' must be escaped.
    /// </summary>
    internal static string EscapeWindowsTerminalDelimiters(string value)
        => value.Replace(";", "\\;", StringComparison.Ordinal);

    internal static string ResolveCmdCommand(string command)
    {
        string? explicitPath = GetExistingExplicitPath(command);
        return explicitPath is null ? command : $"\"{explicitPath}\"";
    }

    internal static string ResolvePowerShellCommand(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
        {
            return command;
        }

        if (command.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            command.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal))
        {
            // A custom CLI may be configured with a full path such as
            // C:\Program Files\Tool\tool.exe; passed raw, PowerShell would run "C:\Program".
            string? explicitPath = GetExistingExplicitPath(command);
            return explicitPath is null ? command : $"& {QuotePowerShellLiteral(explicitPath)}";
        }

        string? resolvedCommand = ResolveCommandPath(command);
        if (string.IsNullOrWhiteSpace(resolvedCommand))
        {
            return command;
        }

        return $"& {QuotePowerShellLiteral(resolvedCommand)}";
    }

    private static string? ResolveCommandPath(string command)
    {
        if (Path.HasExtension(command))
        {
            return ResolveCommandPath(command, [string.Empty]);
        }

        return ResolveCommandPath(command, PowerShellCommandExtensions);
    }

    private static string? ResolveCommandPath(string command, IReadOnlyList<string> extensions)
    {
        foreach (string pathSegment in EnumeratePathSegments())
        {
            foreach (string extension in extensions)
            {
                string candidate = Path.Combine(pathSegment, command + extension);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// Returns the path when <paramref name="command"/> is (optionally quoted) an existing file
    /// path rather than a command line with arguments.
    /// </summary>
    private static string? GetExistingExplicitPath(string command)
    {
        string trimmed = command.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '"' && trimmed[^1] == '"')
        {
            trimmed = trimmed[1..^1];
        }

        if (trimmed.Length == 0 || trimmed.Contains('"', StringComparison.Ordinal))
        {
            return null;
        }

        bool hasSeparator = trimmed.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal) ||
            trimmed.Contains(Path.AltDirectorySeparatorChar, StringComparison.Ordinal);
        return hasSeparator && File.Exists(trimmed) ? trimmed : null;
    }

    internal static string QuotePowerShellLiteral(string value)
    {
        return $"'{value.Replace("'", "''", StringComparison.Ordinal)}'";
    }

    internal static bool IsWindowsTerminalAvailable() => IsCommandAvailable("wt.exe");

    internal static bool IsCommandAvailable(string fileName)
    {
        foreach (string pathSegment in EnumeratePathSegments())
        {
            if (File.Exists(Path.Combine(pathSegment, fileName)))
            {
                return true;
            }
        }

        return false;
    }

    private static IEnumerable<string> EnumeratePathSegments()
    {
        string? pathValue = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathValue))
        {
            yield break;
        }

        foreach (string pathSegment in pathValue.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string normalized = Environment.ExpandEnvironmentVariables(pathSegment.Trim().Trim('"'));
            if (!string.IsNullOrWhiteSpace(normalized))
            {
                yield return normalized;
            }
        }
    }
}

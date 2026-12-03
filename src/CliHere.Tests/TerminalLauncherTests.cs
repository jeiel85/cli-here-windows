using System.Diagnostics;
using CliHere.App.Models;
using CliHere.App.Services;

namespace CliHere.Tests;

public sealed class TerminalLauncherTests
{
    [Fact]
    public void Quote_EscapesEmbeddedDoubleQuotes()
    {
        string raw = "C:\\Work Folder\\\"My Project\"";
        string quoted = TerminalLauncher.Quote(raw);

        Assert.StartsWith("\"", quoted, StringComparison.Ordinal);
        Assert.EndsWith("\"", quoted, StringComparison.Ordinal);
        Assert.Contains("\\\"", quoted, StringComparison.Ordinal);
    }

    [Fact]
    public void QuotePowerShellLiteral_EscapesEmbeddedSingleQuotes()
    {
        string quoted = TerminalLauncher.QuotePowerShellLiteral("C:\\Work's Folder\\codex.cmd");

        Assert.Equal("'C:\\Work''s Folder\\codex.cmd'", quoted);
    }

    [Fact]
    public void CreateStartInfo_WhenRunAsAdministrator_SetsRunAsAndShellExecute()
    {
        using PathScope pathScope = PathScope.CreateEmpty();

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.PowerShell,
            runAsAdministrator: true,
            workingDirectory: "C:\\Work Folder",
            command: "codex");

        Assert.Equal("powershell.exe", psi.FileName);
        Assert.True(psi.UseShellExecute);
        Assert.Equal("runas", psi.Verb);
        Assert.Contains("-ExecutionPolicy Bypass -NoExit -Command \"codex\"", psi.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateStartInfo_WhenPowerShell7Selected_UsesAvailableShell()
    {
        using PathScope pathScope = PathScope.CreateEmpty();

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.PowerShell7,
            runAsAdministrator: false,
            workingDirectory: "C:\\Work Folder",
            command: "codex");

        Assert.True(psi.FileName is "pwsh.exe" or "powershell.exe");
        Assert.Contains("-ExecutionPolicy Bypass -NoExit -Command \"codex\"", psi.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void ResolvePowerShellCommand_WhenCmdShimExists_PrefersCmdOverPowerShellScript()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CliHere.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string cmdPath = Path.Combine(tempDir, "codex.cmd");
        string ps1Path = Path.Combine(tempDir, "codex.ps1");
        File.WriteAllText(cmdPath, "@echo off");
        File.WriteAllText(ps1Path, "Write-Host codex");

        using PathScope pathScope = new(tempDir);

        string resolved = TerminalLauncher.ResolvePowerShellCommand("codex");

        Assert.Equal($"& {TerminalLauncher.QuotePowerShellLiteral(cmdPath)}", resolved);
    }

    [Fact]
    public void CreateStartInfo_WhenCmdShimExists_UsesResolvedCmdPath()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CliHere.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string cmdPath = Path.Combine(tempDir, "codex.cmd");
        File.WriteAllText(cmdPath, "@echo off");

        using PathScope pathScope = new(tempDir);

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.PowerShell,
            runAsAdministrator: false,
            workingDirectory: "C:\\Work Folder",
            command: "codex");

        Assert.Contains($"-ExecutionPolicy Bypass -NoExit -Command \"& '{cmdPath}'\"", psi.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void IsCommandAvailable_UsesRequestedFileName()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CliHere.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        File.WriteAllText(Path.Combine(tempDir, "pwsh.exe"), string.Empty);

        using PathScope pathScope = new(tempDir);

        Assert.True(TerminalLauncher.IsCommandAvailable("pwsh.exe"));
        Assert.False(TerminalLauncher.IsCommandAvailable("wt.exe"));
    }

    [Fact]
    public void CreateStartInfo_WhenCmdMode_UsesCmdExecutable()
    {
        using PathScope pathScope = PathScope.CreateEmpty();

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.Cmd,
            runAsAdministrator: false,
            workingDirectory: "C:\\Work Folder",
            command: "gemini");

        Assert.Equal("cmd.exe", psi.FileName);
        Assert.Contains("/k cd /d \"C:\\Work Folder\" && gemini", psi.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateStartInfo_WhenGitBashMode_UsesBashExecutable()
    {
        using PathScope pathScope = PathScope.CreateEmpty();

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.GitBash,
            runAsAdministrator: false,
            workingDirectory: "C:\\Work Folder",
            command: "gemini");

        Assert.Contains("bash", psi.FileName, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("--cd \"C:\\Work Folder\"", psi.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void CreateStartInfo_WhenGitBashNotAvailable_FallsBackToBash()
    {
        using PathScope pathScope = PathScope.CreateEmpty();

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.GitBash,
            runAsAdministrator: false,
            workingDirectory: "C:\\Work Folder",
            command: "gemini");

        Assert.Contains("bash", psi.FileName, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"D:\")]
    [InlineData(@"C:\Work Folder\")]
    [InlineData(@"C:\한글 폴더\프로젝트 (1)")]
    [InlineData(@"C:\a & b\100% done\x;y")]
    [InlineData(@"C:\odd\\""quote")]
    [InlineData("")]
    public void Quote_RoundTripsThroughWindowsArgumentParser(string value)
    {
        string[] parsed = CommandLineParser.Split($"{TerminalLauncher.Quote(value)} next");

        Assert.Equal([value, "next"], parsed);
    }

    [Fact]
    public void CreateStartInfo_WhenGitBashAndDriveRoot_PassesRootAsSingleArgument()
    {
        using PathScope pathScope = PathScope.CreateEmpty();

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.GitBash,
            runAsAdministrator: false,
            workingDirectory: @"D:\",
            command: "gemini");

        Assert.Equal(["--cd", @"D:\", "-c", "gemini"], CommandLineParser.Split(psi.Arguments));
    }

    [Fact]
    public void CreateStartInfo_WhenWindowsTerminalAndDriveRoot_PassesRootToStartingDirectory()
    {
        using PathScope pathScope = new(CreateTempDirectoryWith("wt.exe"));

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.WindowsTerminal,
            runAsAdministrator: false,
            workingDirectory: @"D:\",
            command: "codex");

        string[] argv = CommandLineParser.Split(psi.Arguments);
        Assert.Equal("wt.exe", psi.FileName);
        Assert.Equal(["-d", @"D:\", "powershell.exe"], argv[..3]);
        Assert.Equal("codex", argv[^1]);
    }

    [Fact]
    public void CreateStartInfo_WhenWindowsTerminalAndFolderHasSemicolon_EscapesWtDelimiter()
    {
        using PathScope pathScope = new(CreateTempDirectoryWith("wt.exe"));

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.WindowsTerminal,
            runAsAdministrator: false,
            workingDirectory: @"C:\work\a;calc.exe",
            command: "codex");

        string[] argv = CommandLineParser.Split(psi.Arguments);
        // wt.exe starts a new subcommand at every ';' not preceded by '\', and turns "\;" into ";".
        Assert.All(argv, arg => Assert.DoesNotMatch(@"(^|[^\\]);", arg));
        Assert.Equal(@"C:\work\a\;calc.exe", argv[1]);
    }

    [Fact]
    public void ResolvePowerShellCommand_WhenExplicitPathWithSpacesExists_InvokesItAsLiteral()
    {
        string toolPath = Path.Combine(CreateTempDirectoryWith("my tool.exe"), "my tool.exe");

        Assert.Equal($"& {TerminalLauncher.QuotePowerShellLiteral(toolPath)}", TerminalLauncher.ResolvePowerShellCommand(toolPath));
        Assert.Equal($"& {TerminalLauncher.QuotePowerShellLiteral(toolPath)}", TerminalLauncher.ResolvePowerShellCommand($"\"{toolPath}\""));
    }

    [Fact]
    public void ResolvePowerShellCommand_WhenPathIncludesArguments_LeavesCommandUnchanged()
    {
        string command = @"C:\tools\tool.exe --flag";

        Assert.Equal(command, TerminalLauncher.ResolvePowerShellCommand(command));
    }

    [Fact]
    public void CreateStartInfo_WhenCmdModeAndExplicitPathWithSpaces_QuotesExecutable()
    {
        using PathScope pathScope = PathScope.CreateEmpty();
        string toolPath = Path.Combine(CreateTempDirectoryWith("my tool.exe"), "my tool.exe");

        ProcessStartInfo psi = TerminalLauncher.CreateStartInfo(
            TerminalMode.Cmd,
            runAsAdministrator: false,
            workingDirectory: @"C:\Work Folder",
            command: toolPath);

        Assert.EndsWith($"&& \"{toolPath}\"", psi.Arguments, StringComparison.Ordinal);
    }

    private static string CreateTempDirectoryWith(string fileName)
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "CliHere.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        File.WriteAllText(Path.Combine(tempDir, fileName), string.Empty);
        return tempDir;
    }

    private sealed class PathScope : IDisposable
    {
        private readonly string? _originalPath;

        public PathScope(string path)
        {
            _originalPath = Environment.GetEnvironmentVariable("PATH");
            Environment.SetEnvironmentVariable("PATH", path);
        }

        public static PathScope CreateEmpty() => new(string.Empty);

        public void Dispose()
        {
            Environment.SetEnvironmentVariable("PATH", _originalPath);
        }
    }
}

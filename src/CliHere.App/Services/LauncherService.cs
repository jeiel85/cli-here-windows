using CliHere.App.Models;

namespace CliHere.App.Services;

public sealed class LauncherService
{
    private readonly CliDefinitionService _cliDefinitionService;
    private readonly SettingsService _settingsService;
    private readonly ITerminalLauncher _terminalLauncher;

    public LauncherService(CliDefinitionService cliDefinitionService, SettingsService settingsService, ITerminalLauncher terminalLauncher)
    {
        _cliDefinitionService = cliDefinitionService;
        _settingsService = settingsService;
        _terminalLauncher = terminalLauncher;
    }

    public void RunCli(string cliId, string folderPath)
    {
        if (string.IsNullOrWhiteSpace(cliId))
        {
            throw new ArgumentException("CLI ID is required.", nameof(cliId));
        }

        folderPath = NormalizeFolderArgument(folderPath);
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            throw new ArgumentException("Folder path is invalid.", nameof(folderPath));
        }

        AppSettings settings = _settingsService.Load();
        CliDefinition cli = _cliDefinitionService.GetById(cliId, settings) ?? throw new ArgumentException("Unknown CLI ID.", nameof(cliId));
        _terminalLauncher.Launch(settings.Terminal, settings.RunAsAdministrator, folderPath, cli.ExecutableName);
    }

    /// <summary>
    /// Repairs the folder argument passed by the Explorer verb <c>"CliHere.exe" run id "%V"</c>.
    /// For a drive root Explorer substitutes <c>D:\</c>, so the command line ends in <c>"D:\"</c>
    /// and the Windows argument parser reads the trailing <c>\"</c> as an escaped quote, yielding
    /// <c>D:"</c>. A double quote can never be part of a Windows path, so trailing quotes are
    /// dropped and a bare drive (<c>D:</c>, which means "current directory on D") is turned back
    /// into its root.
    /// </summary>
    internal static string NormalizeFolderArgument(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath))
        {
            return folderPath;
        }

        string normalized = folderPath.TrimEnd('"');
        if (normalized.Length == 2 && normalized[1] == ':' && char.IsAsciiLetter(normalized[0]))
        {
            normalized += Path.DirectorySeparatorChar;
        }

        return normalized;
    }
}

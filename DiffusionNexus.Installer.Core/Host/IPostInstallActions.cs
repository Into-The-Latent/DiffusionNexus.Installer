namespace DiffusionNexus.Installer.Core.Host;

/// <summary>
/// What the buttons of a finished install, and of its row in the history, do outside the installer's
/// own UI: show the folder, open its log, start what was installed, and close the installer.
///
/// Behind an interface because all of them leave the process — three start one, the last ends this
/// one — so those screens could otherwise only be tested by actually doing those things.
/// </summary>
public interface IPostInstallActions
{
    /// <summary>
    /// Whether this host can close the installer. False outside the Electron shell: a browser tab
    /// showing the app cannot close the process serving it, and a button that silently does
    /// nothing is worse than no button at all.
    /// </summary>
    bool CanCloseInstaller { get; }

    /// <summary>Opens <paramref name="folderPath"/> in the system file manager. Throws if it cannot.</summary>
    void OpenFolder(string folderPath);

    /// <summary>Opens <paramref name="filePath"/> with the program Windows uses for it. Throws if it cannot.</summary>
    void OpenFile(string filePath);

    /// <summary>Starts the installed app via its launcher script. Throws if it cannot.</summary>
    void LaunchApp(string launcherScriptPath);

    /// <summary>Closes the installer. A no-op where <see cref="CanCloseInstaller"/> is false.</summary>
    Task CloseInstallerAsync();

    /// <summary>
    /// Brings the installer's window back: restored if minimized, shown and focused. Used when the
    /// window must ask something about a close, which a minimized window would ask where nobody
    /// sees it (#71). A no-op by default, and where there is no window, so a host or a fake written
    /// before this member keeps compiling.
    /// </summary>
    Task ShowInstallerAsync() => Task.CompletedTask;
}

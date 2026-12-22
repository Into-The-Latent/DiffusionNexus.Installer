namespace DiffusionNexus.Installer.Electron.Services;

/// <summary>
/// How many tiles of the welcome screen's software strip are not fully on screen, before its left
/// edge and after its right edge, as counted by wwwroot/js/jukebox.js. Property names match that
/// module's object literal (Blazor's JS interop serialises with the web defaults, so
/// `hiddenBefore` binds to <see cref="HiddenBefore"/>).
/// </summary>
public sealed record JukeboxEdges(int HiddenBefore, int HiddenAfter);

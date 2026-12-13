using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Models.Installation;

namespace DiffusionNexus.Installer.Tests.Support;

/// <summary>Runs as the install history lists them, for the two history pages' tests.</summary>
internal static class HistoryEntries
{
    public const string InstallerApp = "Easy Workload Installer";
    public const string StudioApp = "DiffusionNexus Studio";

    // 2025, so the date a row shows never turns into "Today" or "Yesterday".
    private static readonly DateTimeOffset Start = new(2025, 3, 8, 13, 5, 2, TimeSpan.Zero);

    public static string Id(int n) => $"20250308-130502Z-{n:x8}";

    public static InstallRunEntry Entry(
        string id, string app, InstallRunStatus status, string folder, bool hasLog = true,
        string? message = null, string? catalog = null, IReadOnlyList<InstallReportEntry>? report = null)
    {
        (InstallRunOutcome Outcome, string Headline)? end = status switch
        {
            InstallRunStatus.Completed => (InstallRunOutcome.Completed, "Installation complete"),
            InstallRunStatus.CompletedWithProblems => (InstallRunOutcome.CompletedWithProblems, "Finished with problems"),
            InstallRunStatus.Failed => (InstallRunOutcome.Failed, "Installation failed"),
            InstallRunStatus.Cancelled => (InstallRunOutcome.Cancelled, "Cancelled"),
            _ => null,
        };

        return new InstallRunEntry(new InstallRunRecord
        {
            Id = id, App = new InstallRunApp(app, "3.0.16"), Kind = InstallRunKind.Install,
            WorkloadName = "ComfyUI - Krea 2 Turbo", TargetFolder = folder, StartedAt = Start, Catalog = catalog,
            EndedAt = end is null ? null : Start.AddMinutes(11), Outcome = end?.Outcome, Headline = end?.Headline,
            Message = end is null ? null : message ?? "The run's message.", Report = report ?? [],
        }, status, hasLog);
    }

    /// <summary>The mock-up's list: six runs of the installer and one of Studio; three are problems.</summary>
    public static IReadOnlyList<InstallRunEntry> Seven(string folder = @"Q:\nope") =>
    [
        Entry(Id(1), InstallerApp, InstallRunStatus.Completed, folder),
        Entry(Id(2), InstallerApp, InstallRunStatus.Failed, folder),
        Entry(Id(3), InstallerApp, InstallRunStatus.CompletedWithProblems, folder),
        Entry(Id(4), InstallerApp, InstallRunStatus.Completed, folder),
        Entry(Id(5), InstallerApp, InstallRunStatus.Cancelled, folder),
        Entry(Id(6), InstallerApp, InstallRunStatus.DidNotFinish, folder),
        Entry(Id(7), StudioApp, InstallRunStatus.Completed, folder),
    ];
}

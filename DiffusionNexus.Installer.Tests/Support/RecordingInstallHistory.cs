using System.Globalization;
using DiffusionNexus.Installer.SDK.Models.Enums;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Services.History;

namespace DiffusionNexus.Installer.Tests.Support;

/// <summary>
/// The install history without a disk: what a run hands it is kept for assertions, and what a page reads is
/// what the test put in. The real one is the SDK's and has its own tests; nothing here may write to the
/// user's real history folder.
/// </summary>
internal sealed class RecordingInstallHistory : IInstallHistory
{
    public List<RecordedRun> Runs { get; } = [];
    public List<InstallRunEntry> Entries { get; } = [];
    public Dictionary<string, string> Logs { get; } = [];

    /// <summary>Makes every writing call throw, as no SDK version should and one day might.</summary>
    public bool ThrowEverywhere { get; init; }

    /// <summary>Makes only <see cref="IInstallRun.AppendLog"/> throw: the run was begun, its log broke.</summary>
    public bool ThrowOnAppend { get; init; }

    public int BeginCalls { get; private set; }

    public IInstallRun Begin(InstallRunStart start)
    {
        BeginCalls++;
        if (ThrowEverywhere) throw new InvalidOperationException("history is broken");

        var run = new RecordedRun(this, $"20261211-130502Z-{(Runs.Count + 1).ToString("x8", CultureInfo.InvariantCulture)}", start);
        Runs.Add(run);
        return run;
    }

    public Task<IReadOnlyList<InstallRunEntry>> ListAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<InstallRunEntry>>([.. Entries]);

    public Task<InstallRunEntry?> GetAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Entries.FirstOrDefault(e => e.Record.Id == id));

    public Task<string?> ReadLogAsync(string id, CancellationToken cancellationToken = default) =>
        Task.FromResult(Logs.GetValueOrDefault(id));

    public string? LogPath(string id) => Logs.ContainsKey(id) ? @"X:\history\" + id + ".log.txt" : null;

    internal sealed class RecordedRun(RecordingInstallHistory owner, string id, InstallRunStart start) : IInstallRun
    {
        public string? Id => id;
        public InstallRunStart Start => start;
        public List<(LogLevel Level, string Message)> Lines { get; } = [];
        public InstallRunEnd? End { get; private set; }
        public int AppendCalls { get; private set; }
        public int CompleteCalls { get; private set; }

        public void AppendLog(DateTimeOffset timestamp, LogLevel level, string message)
        {
            AppendCalls++;
            if (owner.ThrowOnAppend) throw new InvalidOperationException("the log is broken");
            Lines.Add((level, message));
        }

        public void Complete(InstallRunEnd end)
        {
            CompleteCalls++;
            End = end;
        }
    }
}

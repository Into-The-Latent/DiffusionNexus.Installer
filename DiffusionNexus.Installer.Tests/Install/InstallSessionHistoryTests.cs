using DiffusionNexus.Installer.Core.Install;
using DiffusionNexus.Installer.Core.Wizard;
using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.Installation.Existing;
using DiffusionNexus.Installer.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;
using InstallationOptions = DiffusionNexus.Installer.SDK.Services.InstallationOptions;
using SdkLogLevel = DiffusionNexus.Installer.SDK.Models.Enums.LogLevel;

namespace DiffusionNexus.Installer.Tests.Install;

/// <summary>
/// Issue #51: every run is handed to the install history, whatever becomes of it -- and nothing the
/// history does may change how a run ends.
/// </summary>
public class InstallSessionHistoryTests
{
    private static readonly InstallRunApp App = new("Easy Workload Installer", "3.0.16");

    private static async Task<WizardPlan> PlanAsync(
        WizardMode mode = WizardMode.FreshInstall, string folder = @"C:\Installs\Fooocus",
        IReadOnlyList<IWizardModule>? modules = null, IReadOnlyList<WorkloadChoice>? choices = null)
    {
        var workload = new InstallationConfiguration { Name = "Fooocus" };
        workload.Repository.Type = RepositoryType.Fooocus;

        var registry = new WizardModuleRegistry(() => modules ?? []);
        var plan = await registry.BuildPlanAsync(new WizardSelection { Workload = workload, Mode = mode, Choices = choices ?? [] });
        plan.Selection.TargetFolder = folder;
        return plan;
    }

    private static Mock<IInstallationOrchestrator> Orchestrator(Func<InstallationOptions, IProgress<InstallLogEntry>, InstallationResult> run)
    {
        var orchestrator = new Mock<IInstallationOrchestrator>();
        orchestrator
            .Setup(o => o.InstallAsync(
                It.IsAny<InstallationConfiguration>(), It.IsAny<string>(), It.IsAny<InstallationOptions>(),
                It.IsAny<IProgress<InstallLogEntry>>(), It.IsAny<IProgress<InstallationProgress>>(),
                It.IsAny<IProgress<DownloadProgress>>(), It.IsAny<Func<CancellationToken>>(),
                It.IsAny<CancellationToken>()))
            .Returns((InstallationConfiguration _, string _, InstallationOptions options,
                      IProgress<InstallLogEntry>? log, IProgress<InstallationProgress>? _,
                      IProgress<DownloadProgress>? _, Func<CancellationToken>? _, CancellationToken _) =>
                Task.FromResult(run(options, log!)));
        return orchestrator;
    }

    private static Mock<IInstallationOrchestrator> Orchestrator(InstallationResult result) => Orchestrator((_, _) => result);

    private static InstallLogEntry Line(string message) =>
        new() { Timestamp = DateTimeOffset.Now, Level = SdkLogLevel.Info, Message = message };

    private static InstallReportEntry Row(string operation) => new()
    {
        PlannedOperation = operation, Category = InstallReportCategory.Step, Outcome = InstallReportOutcome.Success,
    };

    [Fact]
    public async Task A_successful_run_is_begun_logged_and_completed_once()
    {
        var orchestrator = Orchestrator((options, log) =>
        {
            log.Report(Line("Cloning"));
            options.OnReportRow!(Row("Cloning main repository"));
            return InstallationResult.Success("done", @"C:\Installs\Fooocus\Fooocus");
        });
        var history = new RecordingInstallHistory();
        var session = new InstallSession(orchestrator.Object, history: history, app: App);
        var plan = await PlanAsync();
        var before = DateTimeOffset.Now;

        await session.StartAsync(plan);

        var run = history.Runs.Should().ContainSingle().Subject;
        run.Start.App.Should().Be(App);
        run.Start.Kind.Should().Be(InstallRunKind.Install);
        run.Start.WorkloadName.Should().Be("Fooocus");
        run.Start.WorkloadId.Should().Be(plan.Selection.Workload.Id);
        run.Start.SoftwareType.Should().Be("Fooocus");
        run.Start.TargetFolder.Should().Be(@"C:\Installs\Fooocus");
        run.Start.StartedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.Now);
        run.Start.Catalog.Should().BeNull("this session reads no catalog");
        run.Lines.Select(l => l.Message).Should().Contain("Cloning");
        run.CompleteCalls.Should().Be(1);
        run.End!.Outcome.Should().Be(InstallRunOutcome.Completed);
        run.End.Headline.Should().Be("Installation complete");
        run.End.Message.Should().Be("done");
        run.End.OutcomeText.Should().Be("Completed: done");
        run.End.RepositoryPath.Should().Be(@"C:\Installs\Fooocus\Fooocus");
        run.End.EndedAt.Should().BeOnOrAfter(run.Start.StartedAt);
        run.End.Report.Should().ContainSingle().Which.PlannedOperation.Should().Be("Cloning main repository");
        session.HistoryRunId.Should().Be(run.Id);
        session.Phase.Should().Be(InstallPhase.Completed);
    }

    // The close guard (#71) quits the app the moment the phase leaves Running, so the end must be stored by then.
    [Fact]
    public async Task The_record_is_complete_before_the_run_leaves_Running()
    {
        var history = new RecordingInstallHistory();
        var session = new InstallSession(Orchestrator(InstallationResult.Success("done")).Object, history: history, app: App);
        int? completeCallsWhenEnded = null;
        session.Changed += () =>
        {
            if (session.Phase != InstallPhase.Running) completeCallsWhenEnded ??= history.Runs[0].CompleteCalls;
        };

        await session.StartAsync(await PlanAsync());

        completeCallsWhenEnded.Should().Be(1);
    }

    [Fact]
    public async Task A_failed_run_is_completed_as_failed()
    {
        var history = new RecordingInstallHistory();
        var session = new InstallSession(Orchestrator(InstallationResult.Failure("no Python")).Object, history: history, app: App);

        await session.StartAsync(await PlanAsync());

        var end = history.Runs.Should().ContainSingle().Subject.End!;
        (end.Outcome, end.Headline, end.OutcomeText).Should().Be((InstallRunOutcome.Failed, "Installation failed", "Failed: no Python"));
    }

    [Fact]
    public async Task A_cancelled_run_is_completed_as_cancelled()
    {
        var history = new RecordingInstallHistory();
        var session = new InstallSession(
            Orchestrator((_, _) => throw new OperationCanceledException()).Object, history: history, app: App);

        await session.StartAsync(await PlanAsync());

        var end = history.Runs.Should().ContainSingle().Subject.End!;
        (end.Outcome, end.Headline, end.Message).Should().Be((InstallRunOutcome.Cancelled, "Cancelled", "Installation cancelled."));
    }

    [Fact]
    public async Task A_run_whose_orchestrator_throws_is_completed_as_failed()
    {
        var history = new RecordingInstallHistory();
        var session = new InstallSession(
            Orchestrator((_, _) => throw new InvalidOperationException("boom")).Object, history: history, app: App);

        await session.StartAsync(await PlanAsync());

        var end = history.Runs.Should().ContainSingle().Subject.End!;
        (end.Outcome, end.Message).Should().Be((InstallRunOutcome.Failed, "Installation failed: boom"));
    }

    [Fact]
    public async Task A_models_only_run_records_its_kind_and_headline()
    {
        var history = new RecordingInstallHistory();
        var session = new InstallSession(Orchestrator(InstallationResult.Success("ok")).Object, history: history, app: App);

        await session.StartAsync(await PlanAsync(WizardMode.ModelsOnly));

        var run = history.Runs.Should().ContainSingle().Subject;
        run.Start.Kind.Should().Be(InstallRunKind.ModelDownload);
        run.End!.Headline.Should().Be("Download complete");
    }

    // A merged or an update run works on a workload object made for that run; its Guid names nothing.
    [Theory]
    [InlineData(WizardMode.UpdateExisting, false)]
    [InlineData(WizardMode.FreshInstall, true)]
    public async Task A_run_without_one_catalog_workload_records_no_workload_id(WizardMode mode, bool multiple)
    {
        var history = new RecordingInstallHistory();
        var session = new InstallSession(Orchestrator(InstallationResult.Success("ok")).Object, history: history, app: App);
        IReadOnlyList<WorkloadChoice> choices = multiple
            ? [new WorkloadChoice(new InstallationConfiguration { Name = "A" }, 0)]
            : [];

        await session.StartAsync(await PlanAsync(mode, choices: choices));

        history.Runs.Should().ContainSingle().Which.Start.WorkloadId.Should().BeNull();
    }

    [Fact]
    public async Task The_catalog_line_is_in_the_record_and_in_its_log()
    {
        var history = new RecordingInstallHistory();
        var session = new InstallSession(Orchestrator(InstallationResult.Success("done")).Object,
            catalog: new FakeCatalogProvenance(() => "Catalog v5 (Stable, 51e1684)"), history: history, app: App);

        await session.StartAsync(await PlanAsync());

        var run = history.Runs.Should().ContainSingle().Subject;
        run.Start.Catalog.Should().Be("Catalog v5 (Stable, 51e1684)");
        run.Lines.Select(l => l.Message).Should().ContainSingle(m => m == "Catalog v5 (Stable, 51e1684)");
    }

    [Fact]
    public async Task Every_line_the_run_buffered_reached_the_record()
    {
        var folder = Directory.CreateTempSubdirectory("dn-session-history-").FullName;
        try
        {
            var history = new RecordingInstallHistory();
            var session = new InstallSession(Orchestrator((_, log) =>
                {
                    log.Report(Line("one"));
                    log.Report(Line("two"));
                    return InstallationResult.Success("done");
                }).Object,
                catalog: new FakeCatalogProvenance(() => "Catalog v5 (Stable, 51e1684)"), history: history, app: App);

            await session.StartAsync(await PlanAsync(folder: folder));

            var lines = history.Runs.Should().ContainSingle().Subject.Lines;
            lines.Should().Equal(session.LogLines.Select(l => (l.Level, l.Message)));
            lines.Should().HaveCount(4);
            lines[^1].Message.Should().StartWith("Log saved to: ");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_run_that_fails_before_it_reaches_the_orchestrator_is_still_recorded()
    {
        var module = new Mock<IWizardModule>();
        module.Setup(m => m.AppliesTo(It.IsAny<WizardSelection>())).Returns(true);
        module.Setup(m => m.UsedIn(It.IsAny<WizardMode>())).Returns(true);
        module.Setup(m => m.Contribute(It.IsAny<InstallationOptionsDraft>())).Throws(new InvalidOperationException("bad module"));
        var orchestrator = Orchestrator(InstallationResult.Success("never"));
        var history = new RecordingInstallHistory();
        var session = new InstallSession(orchestrator.Object,
            catalog: new FakeCatalogProvenance(() => "Catalog v5 (Stable, 51e1684)"), history: history, app: App);

        await session.StartAsync(await PlanAsync(modules: [module.Object]));

        orchestrator.Invocations.Should().BeEmpty();
        var run = history.Runs.Should().ContainSingle().Subject;
        run.End!.Outcome.Should().Be(InstallRunOutcome.Failed);
        run.End.Message.Should().Contain("bad module");
        run.Start.Catalog.Should().Be("Catalog v5 (Stable, 51e1684)");
        run.Lines.Should().Equal(session.LogLines.Select(l => (l.Level, l.Message)));
        session.HistoryRunId.Should().Be(run.Id);
    }

    [Fact]
    public async Task A_history_that_throws_never_stops_a_run_from_ending()
    {
        var history = new RecordingInstallHistory { ThrowOnBegin = true };
        var session = new InstallSession(Orchestrator((_, log) =>
        {
            log.Report(Line("Cloning"));
            return InstallationResult.Success("done");
        }).Object, history: history, app: App);
        var changed = 0;
        session.Changed += () => changed++;

        await session.StartAsync(await PlanAsync());

        session.Phase.Should().Be(InstallPhase.Completed);
        session.Result!.IsSuccess.Should().BeTrue();
        session.HistoryRunId.Should().BeNull();
        changed.Should().BeGreaterThan(0);
        history.BeginCalls.Should().Be(1, "a history that refused the run once is not asked again at its end");
    }

    [Fact]
    public async Task A_record_whose_end_cannot_be_stored_does_not_fail_the_run()
    {
        var history = new RecordingInstallHistory { ThrowOnComplete = true };
        var session = new InstallSession(Orchestrator(InstallationResult.Success("done")).Object, history: history, app: App);
        var endSeen = false;
        session.Changed += () => endSeen |= session.Phase == InstallPhase.Completed;

        // Awaited bare: an exception leaving StartAsync would take the install screen down.
        await session.StartAsync(await PlanAsync());

        history.Runs.Should().ContainSingle().Which.CompleteCalls.Should().Be(1);
        session.Phase.Should().Be(InstallPhase.Completed);
        endSeen.Should().BeTrue();
    }

    [Fact]
    public async Task A_record_whose_log_breaks_gets_no_more_lines_but_still_its_end()
    {
        var history = new RecordingInstallHistory { ThrowOnAppend = true };
        var session = new InstallSession(Orchestrator((_, log) =>
        {
            log.Report(Line("one"));
            log.Report(Line("two"));
            return InstallationResult.Success("done");
        }).Object, history: history, app: App);

        await session.StartAsync(await PlanAsync());

        var run = history.Runs.Should().ContainSingle().Subject;
        run.AppendCalls.Should().Be(1);
        run.End!.Outcome.Should().Be(InstallRunOutcome.Completed);
        session.Phase.Should().Be(InstallPhase.Completed);
        session.LogLines.Select(l => l.Message).Should().Contain(["one", "two"]);
    }

    [Fact]
    public async Task Without_a_history_nothing_is_recorded_and_the_run_is_as_before()
    {
        var session = new InstallSession(Orchestrator(InstallationResult.Success("done")).Object);

        await session.StartAsync(await PlanAsync());

        session.Phase.Should().Be(InstallPhase.Completed);
        session.HistoryRunId.Should().BeNull();
    }

    [Fact]
    public async Task A_second_run_gets_its_own_record()
    {
        var history = new RecordingInstallHistory();
        var session = new InstallSession(Orchestrator(InstallationResult.Success("done")).Object, history: history, app: App);

        await session.StartAsync(await PlanAsync());
        var first = session.HistoryRunId;
        await session.StartAsync(await PlanAsync());

        history.Runs.Should().HaveCount(2);
        session.HistoryRunId.Should().Be(history.Runs[1].Id).And.NotBe(first);
        history.Runs.Should().OnlyContain(r => r.CompleteCalls == 1);
    }
}

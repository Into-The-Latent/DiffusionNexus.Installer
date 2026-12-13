using DiffusionNexus.Installer.Core.Install;
using DiffusionNexus.Installer.Core.Updates;
using DiffusionNexus.Installer.Core.Wizard;
using DiffusionNexus.Installer.SDK.Catalog;
using DiffusionNexus.Installer.SDK.Catalog.Packaging;
using DiffusionNexus.Installer.SDK.Catalog.Updates;
using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.Enums;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services.Settings;
using DiffusionNexus.Installer.Tests.Support;
using FluentAssertions;
using Moq;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Updates;

public sealed class CatalogUpdateCoordinatorTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dn-coordinator-{Guid.NewGuid():N}");
    private readonly FakeCatalogUpdateService _service = new();
    private readonly Mock<ICatalog> _catalog = new();
    private readonly CatalogOptions _options;
    private readonly Mock<IUserSettingsRepository> _settings = new();
    private readonly Mock<IInstallSession> _session = new();
    private readonly UserSettings _saved = new() { UserName = "tester" };
    private string? _environment;

    public CatalogUpdateCoordinatorTests()
    {
        Directory.CreateDirectory(_dir);
        _options = new CatalogOptions { InstalledCatalogPath = Path.Combine(_dir, "catalog") };
        _settings.Setup(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>())).ReturnsAsync(_saved);
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync((UserSettings s, CancellationToken _) => s);
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Idle);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private string ConfirmationsPath => Path.Combine(_dir, CatalogChannelConfirmations.FileName);

    /// <summary>A new coordinator is a restart: it shares only the files with the ones before it.</summary>
    private CatalogUpdateCoordinator Create(bool includeDrafts = false) =>
        new(_service, _catalog.Object, _options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(includeDrafts),
            confirmations: new CatalogChannelConfirmations(ConfirmationsPath));

    /// <summary>SDK 2.3.0 shared folders (what the installer runs with): one folder per channel under a shared root.</summary>
    private CatalogOptions Shared(CatalogChannel followed = CatalogChannel.Stable) =>
        new() { SharedRoot = Path.Combine(_dir, "shared"), Channel = followed };

    private CatalogUpdateCoordinator Create(CatalogOptions options, CatalogChannelConfirmations? confirmations = null) =>
        new(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false),
            confirmations: confirmations ?? new CatalogChannelConfirmations(ConfirmationsPath));

    /// <summary>What an apply leaves on disk. A channel is recorded per section, as SDK 2.1.0 does; null is a 2.0.0 state.</summary>
    private void WriteInstalledState(int version, CatalogChannel? channel = null) =>
        State(version, channel).Save(_options.InstalledCatalogPath);

    private static LocalCatalogState State(int version, CatalogChannel? channel) => new()
    {
        Workloads = new SectionState(version, "abc", DateTimeOffset.UtcNow) { Channel = channel },
        Workflows = new SectionState(version, "abc", DateTimeOffset.UtcNow) { Channel = channel },
    };

    /// <summary>A switch returns once the choice is saved; the download or the check of the folder runs on like ApplyAsync.</summary>
    private static void Settle(CatalogUpdateCoordinator coordinator) =>
        SpinWait.SpinUntil(() => coordinator.Phase is not (CatalogUpdatePhase.Applying or CatalogUpdatePhase.Checking), 10_000).Should().BeTrue();

    // ----- channel -----

    [Fact]
    public async Task The_first_check_resolves_the_saved_channel_into_the_sdk_options()
    {
        _saved.CatalogChannel = "Preview";
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.ChannelSource.Should().Be(CatalogChannelSource.Setting);
        _options.Channel.Should().Be(CatalogChannel.Preview, "CheckAsync in the SDK reads this and nothing else");
    }

    [Fact]
    public async Task The_environment_variable_wins_over_the_saved_channel()
    {
        _saved.CatalogChannel = "Preview";
        _environment = "stable";
        using var coordinator = Create();

        await coordinator.CheckAsync();

        (coordinator.Channel, coordinator.ChannelSource).Should().Be((CatalogChannel.Stable, CatalogChannelSource.Environment));
    }

    [Fact]
    public async Task An_unreadable_settings_file_falls_back_to_stable_and_still_checks()
    {
        _settings.Setup(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("locked"));
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.ChannelSource.Should().Be(CatalogChannelSource.Default);
        _service.CheckCalls.Should().Be(1);
    }

    // The app updater follows the same channel and runs its startup check on its own, so it has
    // to be able to ask for the channel without a catalog check having happened first.
    [Fact]
    public async Task The_channel_can_be_resolved_without_running_a_check()
    {
        _saved.CatalogChannel = "Preview";
        using var coordinator = Create();

        var channel = await coordinator.ResolveChannelAsync();

        channel.Should().Be(CatalogChannel.Preview);
        coordinator.ChannelSource.Should().Be(CatalogChannelSource.Setting);
        _options.Channel.Should().Be(CatalogChannel.Preview);
        _service.CheckCalls.Should().Be(0);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Idle);
    }

    [Fact]
    public async Task Resolving_the_channel_never_throws_and_falls_back_to_stable()
    {
        _settings.Setup(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new InvalidOperationException("boom"));
        using var coordinator = Create();

        var channel = await coordinator.ResolveChannelAsync();

        channel.Should().Be(CatalogChannel.Stable);
    }

    [Fact]
    public async Task Resolving_the_channel_reads_the_settings_once()
    {
        using var coordinator = Create();

        await coordinator.ResolveChannelAsync();
        await coordinator.ResolveChannelAsync();
        await coordinator.CheckAsync();

        _settings.Verify(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    // A resolve that read the OLD saved value before a switch saved the new one must not land its
    // answer after the switch: the app updater would then follow the channel the user just left.
    [Fact]
    public async Task A_resolve_that_straddles_a_channel_switch_does_not_undo_it()
    {
        var read = new TaskCompletionSource<UserSettings>();
        _settings.SetupSequence(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>()))
                 .Returns(read.Task)
                 .ReturnsAsync(_saved)
                 .ReturnsAsync(_saved);
        using var coordinator = Create();

        var resolving = coordinator.ResolveChannelAsync();
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        read.SetResult(new UserSettings { UserName = "tester", CatalogChannel = "Stable" });

        (await resolving).Should().Be(CatalogChannel.Preview);
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        _options.Channel.Should().Be(CatalogChannel.Preview);
    }

    [Fact]
    public void The_override_path_is_the_sdk_options_override_path()
    {
        _options.LocalOverridePath = @"E:\Repos\DiffusionNexus.Catalog";
        using var coordinator = Create();
        coordinator.OverridePath.Should().Be(@"E:\Repos\DiffusionNexus.Catalog");
    }

    // ----- check -----

    [Fact]
    public async Task A_check_stores_the_outcome_reloads_the_installed_state_and_ends_checked()
    {
        WriteInstalledState(3);
        _service.NextCheck = () => CatalogChecks.Available(4);
        using var coordinator = Create();
        var raised = 0;
        coordinator.Changed += () => raised++;

        await coordinator.CheckAsync();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.LastCheck!.Outcome.Should().Be(CatalogUpdateOutcome.UpdatesAvailable);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(3);
        coordinator.UpdateAvailable.Should().BeTrue();
        coordinator.CanApply.Should().BeTrue();
        raised.Should().BeGreaterThanOrEqualTo(2, "once entering Checking, once leaving it");
    }

    [Fact]
    public async Task An_up_to_date_check_offers_nothing()
    {
        using var coordinator = Create();
        await coordinator.CheckAsync();

        coordinator.UpdateAvailable.Should().BeFalse();
        coordinator.CanApply.Should().BeFalse();
        coordinator.ApplyBlockedReason.Should().BeNull();
    }

    [Fact]
    public async Task A_second_check_while_one_is_running_joins_it_instead_of_calling_the_sdk_again()
    {
        _service.HoldCheck = new TaskCompletionSource();
        using var coordinator = Create();

        var first = coordinator.CheckAsync();
        var second = coordinator.CheckAsync();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checking);

        _service.HoldCheck.SetResult();
        await Task.WhenAll(first, second);

        _service.CheckCalls.Should().Be(1);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
    }

    // ----- apply refusals (the download itself is Task 5) -----

    [Fact]
    public async Task Apply_is_refused_before_a_check_found_an_update()
    {
        using var coordinator = Create();

        await coordinator.ApplyAsync();
        await coordinator.CheckAsync();          // up to date
        await coordinator.ApplyAsync();

        _service.ApplyCalls.Should().Be(0);
    }

    [Fact]
    public async Task Apply_is_refused_while_an_install_is_running_and_says_which_one()
    {
        var plan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = new InstallationConfiguration { Name = "Krea-2-Turbo" } });
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _session.SetupGet(s => s.Plan).Returns(plan);
        _service.NextCheck = () => CatalogChecks.Available();
        using var coordinator = Create();
        await coordinator.CheckAsync();

        coordinator.UpdateAvailable.Should().BeTrue();
        coordinator.CanApply.Should().BeFalse();
        coordinator.ApplyBlockedReason.Should().Be("It can be applied once Krea-2-Turbo has finished.");

        await coordinator.ApplyAsync();
        _service.ApplyCalls.Should().Be(0);
    }

    // ----- apply -----

    private async Task<CatalogUpdateCoordinator> CheckedWithUpdateAsync()
    {
        WriteInstalledState(3);
        _service.NextCheck = () => CatalogChecks.Available(4);
        var coordinator = Create();
        await coordinator.CheckAsync();
        return coordinator;
    }

    [Fact]
    public async Task Apply_sends_both_sections_forwards_progress_and_ends_applied()
    {
        _service.HoldApply = new TaskCompletionSource();
        using var coordinator = await CheckedWithUpdateAsync();
        var raised = 0;
        coordinator.Changed += () => raised++;

        var apply = coordinator.ApplyAsync();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applying);
        coordinator.CanApply.Should().BeFalse("a second click must not start a second download");
        SpinWait.SpinUntil(() => _service.Progress is not null, 10_000).Should().BeTrue();
        _service.AppliedSections.Should().Be(CatalogSections.All);

        _service.Progress!.Report(new CatalogDownloadProgress(50, 100));
        coordinator.Progress.Should().Be(new CatalogDownloadProgress(50, 100));
        var raisedBeforeFinish = raised;
        raisedBeforeFinish.Should().BeGreaterThanOrEqualTo(2, "entering Applying and the progress report");

        WriteInstalledState(4);   // what the SDK's swap leaves on disk
        _service.HoldApply.SetResult();
        await apply;

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.LastApply.Should().Be(new CatalogApplyResult(CatalogSections.All, CatalogSections.None, null));
        coordinator.ContentGeneration.Should().Be(1);
        coordinator.Progress.Should().BeNull();
        coordinator.Installed!.HighestCatalogVersion.Should().Be(4);
        coordinator.UpdateAvailable.Should().BeFalse("the dot and the notice go away once it is in");
        coordinator.CanApply.Should().BeFalse();
        raised.Should().BeGreaterThan(raisedBeforeFinish);
    }

    [Fact]
    public async Task A_failed_apply_returns_to_checked_with_the_error_so_it_can_be_retried()
    {
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "sha256 mismatch");
        using var coordinator = await CheckedWithUpdateAsync();

        await coordinator.ApplyAsync();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.LastApply!.Error.Should().Be("sha256 mismatch");
        coordinator.ContentGeneration.Should().Be(0, "nothing landed");
        coordinator.UpdateAvailable.Should().BeTrue();
        coordinator.CanApply.Should().BeTrue();
    }

    [Fact]
    public async Task A_second_check_after_a_failed_apply_clears_the_stale_error()
    {
        // LastApply is read directly by the failure line, not gated through LastCheck's outcome --
        // so without CheckAsync clearing it, a fresh check would sit right under a retry banner
        // for an apply nobody has attempted since.
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "sha256 mismatch");
        using var coordinator = await CheckedWithUpdateAsync();
        await coordinator.ApplyAsync();
        coordinator.LastApply!.Error.Should().Be("sha256 mismatch");

        await coordinator.CheckAsync();

        coordinator.LastApply.Should().BeNull();
    }

    [Fact]
    public async Task A_partial_apply_also_returns_to_checked()
    {
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.Workloads, CatalogSections.Workflows, "workflows/ locked");
        using var coordinator = await CheckedWithUpdateAsync();

        await coordinator.ApplyAsync();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.LastApply!.Applied.Should().Be(CatalogSections.Workloads);
        coordinator.ContentGeneration.Should().Be(1, "the workloads did land, whatever the phase says");
    }

    [Fact]
    public async Task A_cancelled_apply_returns_to_checked_without_an_error()
    {
        _service.ThrowCancelledOnApply = true;
        using var coordinator = await CheckedWithUpdateAsync();

        await coordinator.ApplyAsync();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.LastApply.Should().BeNull();
        coordinator.ContentGeneration.Should().Be(0);
        coordinator.Progress.Should().BeNull();
    }

    // The SDK catches only I/O errors per section: anything else escapes after an earlier section
    // may have been swapped in, without the SDK invalidating its cache. The state file, written in
    // the same step as each swap, says what landed (PR #44 review).
    [Fact]
    public async Task An_apply_that_throws_after_a_section_landed_reports_it_and_refreshes_the_catalog()
    {
        // The applier's per-section write: Workloads swapped in, Workflows left as it was.
        _service.OnApply = () =>
        {
            var state = LocalCatalogState.Read(_options.InstalledCatalogPath);
            state.Workloads = new SectionState(4, "def", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Stable };
            state.Save(_options.InstalledCatalogPath);
        };
        _service.ApplyFailure = new InvalidOperationException("workflows: unexpected");
        using var coordinator = await CheckedWithUpdateAsync();

        await coordinator.ApplyAsync();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.LastApply.Should().Be(new CatalogApplyResult(CatalogSections.Workloads, CatalogSections.Workflows, "workflows: unexpected"));
        coordinator.LastApplyUncertain.Should().BeFalse();
        coordinator.ContentGeneration.Should().Be(1);
        coordinator.Installed!.Workloads!.CatalogVersion.Should().Be(4);
        _catalog.Verify(c => c.Invalidate(), Times.Once, "the SDK skipped its own invalidate on the throw");
    }

    [Fact]
    public async Task An_apply_that_throws_before_anything_landed_says_nothing_was_changed()
    {
        _service.ApplyFailure = new InvalidOperationException("download: unexpected");
        using var coordinator = await CheckedWithUpdateAsync();

        await coordinator.ApplyAsync();

        coordinator.LastApply.Should().Be(new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "download: unexpected"));
        coordinator.LastApplyUncertain.Should().BeFalse();
        coordinator.ContentGeneration.Should().Be(0);
        _catalog.Verify(c => c.Invalidate(), Times.Never);
    }

    [Fact]
    public async Task An_apply_that_throws_over_an_unreadable_state_assumes_something_landed()
    {
        // A needless "Back goes home" is cheap; a missed one is #32. The page must not claim
        // "nothing was changed" either.
        using var coordinator = await CheckedWithUpdateAsync();
        WriteInstalledState(3);
        var stateFile = Path.Combine(_options.InstalledCatalogPath, CatalogSchema.StateFileName);
        using var held = new FileStream(stateFile, FileMode.Open, FileAccess.Read, FileShare.None);
        _service.ApplyFailure = new InvalidOperationException("workflows: unexpected");

        await coordinator.ApplyAsync();

        coordinator.LastApply!.Applied.Should().Be(CatalogSections.None);
        coordinator.LastApplyUncertain.Should().BeTrue();
        coordinator.ContentGeneration.Should().Be(1);
        _catalog.Verify(c => c.Invalidate(), Times.Once);
    }

    [Fact]
    public async Task An_apply_that_throws_after_both_sections_landed_is_no_longer_offered()
    {
        // The content is installed; offering it again would put the dot back for nothing.
        _service.OnApply = () => WriteInstalledState(4, CatalogChannel.Stable);
        _service.ApplyFailure = new InvalidOperationException("cleanup: unexpected");
        using var coordinator = await CheckedWithUpdateAsync();

        await coordinator.ApplyAsync();

        coordinator.LastApply.Should().Be(new CatalogApplyResult(CatalogSections.All, CatalogSections.None, "cleanup: unexpected"));
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.UpdateAvailable.Should().BeFalse();
        coordinator.CanApply.Should().BeFalse();
    }

    [Fact]
    public async Task A_failing_cache_refresh_after_a_throw_does_not_strand_the_apply()
    {
        // No update deadlock: an escape from the last-chance catch would leave the phase on
        // Applying with no Raise, and every later check and apply refused until a restart.
        _service.OnApply = () => WriteInstalledState(4, CatalogChannel.Stable);
        _service.ApplyFailure = new InvalidOperationException("workflows: unexpected");
        _catalog.Setup(c => c.Invalidate()).Throws(new InvalidOperationException("cache gone"));
        using var coordinator = await CheckedWithUpdateAsync();
        var raised = 0;
        coordinator.Changed += () => raised++;

        await coordinator.ApplyAsync();

        coordinator.Phase.Should().NotBe(CatalogUpdatePhase.Applying);
        raised.Should().BeGreaterThanOrEqualTo(2, "entering Applying and leaving it");
        await coordinator.CheckAsync();
        _service.CheckCalls.Should().Be(2, "a later check runs");
    }

    [Fact]
    public async Task A_check_requested_while_applying_is_a_no_op_that_does_not_wait_for_the_download()
    {
        // Handing back the apply's task would leave "Check for updates" stuck on "Checking..."
        // for the whole download -- the same trap ApplyAsync's refusals already avoid.
        _service.HoldApply = new TaskCompletionSource();
        using var coordinator = await CheckedWithUpdateAsync();
        var apply = coordinator.ApplyAsync();

        var check = coordinator.CheckAsync();

        check.IsCompletedSuccessfully.Should().BeTrue();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applying, "the refused check must not disturb the apply");
        _service.CheckCalls.Should().Be(1);

        _service.HoldApply.SetResult();
        await apply;
    }

    [Fact]
    public async Task Progress_raises_changed_only_when_the_displayed_value_moves()
    {
        // The SDK reports on every ~80 KB read; the pages show a whole percent (or 0.1 MB without
        // a total), so thousands of reports are at most ~100 distinct renders.
        _service.HoldApply = new TaskCompletionSource();
        using var coordinator = await CheckedWithUpdateAsync();
        var apply = coordinator.ApplyAsync();
        SpinWait.SpinUntil(() => _service.Progress is not null, 10_000).Should().BeTrue();
        var raised = 0;
        coordinator.Changed += () => raised++;

        for (var bytes = 1; bytes <= 1000; bytes++)
            _service.Progress!.Report(new CatalogDownloadProgress(bytes, 100_000));   // 0% .. 1%

        raised.Should().BeLessThanOrEqualTo(2);
        coordinator.Progress.Should().Be(new CatalogDownloadProgress(1000, 100_000), "the latest value is always stored");

        raised = 0;
        _service.Progress!.Report(new CatalogDownloadProgress(50_000, 100_000));
        raised.Should().Be(1, "a new percent is a new render");

        raised = 0;
        for (var bytes = 1; bytes <= 50_000; bytes++)
            _service.Progress!.Report(new CatalogDownloadProgress(bytes, null));      // under 0.1 MB
        raised.Should().BeLessThanOrEqualTo(2);

        _service.HoldApply.SetResult();
        await apply;
    }

    [Fact]
    public async Task After_a_successful_apply_a_new_check_can_run()
    {
        using var coordinator = await CheckedWithUpdateAsync();
        await coordinator.ApplyAsync();
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate);

        await coordinator.CheckAsync();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        _service.CheckCalls.Should().Be(2);
    }

    // ----- channel switch (#39: preview, warn, switch, fall through) -----

    private static CatalogUpdateCheck StableRemoves(string workload) =>
        CatalogChecks.Available(4, CatalogChannel.Stable, workloads: [CatalogChecks.WorkloadRemoved(workload, "V1.0")]);

    private CatalogUpdateCoordinator CreateOnPreview(int installed = 5)
    {
        _saved.CatalogChannel = "Preview";
        WriteInstalledState(installed, CatalogChannel.Preview);
        return Create();
    }

    private void VerifyNothingSaved() =>
        _settings.Verify(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()), Times.Never);

    private void VerifySaved(string channel) =>
        _settings.Verify(s => s.SaveAsync(It.Is<UserSettings>(u => u.CatalogChannel == channel), It.IsAny<CancellationToken>()), Times.Once);

    [Fact]
    public async Task A_switch_previews_the_target_channel_without_repointing_the_sdk()
    {
        _service.HoldCheck = new TaskCompletionSource();
        using var coordinator = CreateOnPreview();

        var switching = coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        SpinWait.SpinUntil(() => _service.PreviewedChannels.Count > 0, 10_000).Should().BeTrue();
        _service.PreviewedChannels.Should().Equal(CatalogChannel.Stable);
        _service.CheckCalls.Should().Be(0, "the configured-channel check reads the option the preview must not touch");
        _options.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checking);
        VerifyNothingSaved();

        _service.HoldCheck.SetResult();
        await switching;
    }

    [Fact]
    public async Task A_switch_that_removes_or_changes_something_waits_for_an_answer_and_saves_nothing()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        using var coordinator = CreateOnPreview();
        await coordinator.CheckAsync();
        var before = coordinator.LastCheck;

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        coordinator.PendingSwitch.Should().NotBeNull();
        coordinator.PendingSwitch!.Target.Should().Be(CatalogChannel.Stable);
        coordinator.PendingSwitch.Warning.Removed.Should().Equal("Qwen-Image-2.1");
        VerifyNothingSaved();
        _service.ApplyCalls.Should().Be(0);
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        _options.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.LastCheck.Should().BeSameAs(before, "what was on the page stays until the user answers");
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
    }

    [Fact]
    public async Task A_changed_workflow_needs_an_answer_too()
    {
        _service.NextPreview = _ => CatalogChecks.Available(4, CatalogChannel.Stable, workloads: [],
            workflows: [CatalogChecks.WorkflowUpdated("Upscale", "V2", "V1", "Krea-2-Turbo")]);
        using var coordinator = CreateOnPreview();

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        coordinator.PendingSwitch.Should().NotBeNull();
        _service.ApplyCalls.Should().Be(0);
    }

    [Fact]
    public async Task Switching_saves_the_preference_then_applies_the_previewed_check()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        var appliesAtSave = -1;
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync((UserSettings s, CancellationToken _) => { appliesAtSave = _service.ApplyCalls; return s; });
        using var coordinator = CreateOnPreview();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        var preview = coordinator.PendingSwitch!.Preview;
        _service.OnApply = () => WriteInstalledState(4, CatalogChannel.Stable);

        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        VerifySaved("Stable");
        appliesAtSave.Should().Be(0, "the preference is saved before the download starts, so a failed download cannot lose the choice");
        _service.AppliedCheck.Should().BeSameAs(preview, "the apply downloads from and stamps the channel the preview read");
        _service.AppliedSections.Should().Be(CatalogSections.All);
        _service.CheckCalls.Should().Be(0, "no second check: the preview is what the user agreed to, and the SDK checked the target folder itself before landing it");
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        _options.Channel.Should().Be(CatalogChannel.Stable);
        coordinator.PendingSwitch.Should().BeNull();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.ContentGeneration.Should().Be(1, "a switch's apply changes content like any other");
        coordinator.Installed!.HighestCatalogVersion.Should().Be(4);
        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    [Fact]
    public async Task Keep_saves_nothing_and_leaves_everything_as_it_was()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        using var coordinator = CreateOnPreview();
        await coordinator.CheckAsync();
        var before = coordinator.LastCheck;
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        var raised = 0;
        coordinator.Changed += () => raised++;

        coordinator.KeepChannel();

        coordinator.PendingSwitch.Should().BeNull();
        VerifyNothingSaved();
        _service.ApplyCalls.Should().Be(0);
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.LastCheck.Should().BeSameAs(before);
        coordinator.SwitchIncomplete.Should().BeFalse();
        coordinator.ContentGeneration.Should().Be(0, "a previewed switch that was kept changed nothing");
        raised.Should().Be(1, "the radio snaps back on that render");

        await coordinator.CheckAsync();
        _service.CheckCalls.Should().Be(2, "Keep ends the switch, so checks run again");
    }

    [Fact]
    public async Task A_switch_that_only_adds_applies_without_asking()
    {
        _service.NextPreview = _ => CatalogChecks.Available(6, CatalogChannel.Stable, workloads: [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = CreateOnPreview();

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull();
        VerifySaved("Stable");
        _service.ApplyCalls.Should().Be(1);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
    }

    [Fact]
    // #53: the target channel's folder may not exist yet (SDK 2.3.0 keeps one per channel). The SDK's
    // apply of a switch preview checks that folder itself and fills it when it is missing or behind.
    public async Task A_switch_to_the_same_content_still_hands_the_preview_to_the_sdk()
    {
        _saved.CatalogChannel = "Preview";
        var options = Shared(CatalogChannel.Preview);
        State(5, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.None, null);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        coordinator.PendingSwitch!.Downloads.Should().BeTrue("#56: nothing downloads until the user has said so");
        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull();
        VerifySaved("Stable");
        _service.ApplyCalls.Should().Be(1);
        _service.AppliedCheck!.Outcome.Should().Be(CatalogUpdateOutcome.UpToDate);
        _service.AppliedCheck.IsSwitchPreview.Should().BeTrue();
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked, "nothing landed, so nothing was 'updated'");
        coordinator.LastCheck!.Outcome.Should().Be(CatalogUpdateOutcome.UpToDate);
        coordinator.LastCheck.Channel.Should().Be(CatalogChannel.Stable);
        coordinator.ContentGeneration.Should().Be(1, "the app reads another folder now, downloaded or not");
        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    [Fact]
    public async Task A_failed_preview_still_saves_the_preference_and_keeps_the_installed_content()
    {
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "No such host is known.") with { Channel = channel };
        using var coordinator = CreateOnPreview();

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        VerifySaved("Stable");
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        _service.ApplyCalls.Should().Be(0);
        coordinator.PendingSwitch.Should().BeNull();
        coordinator.SwitchIncomplete.Should().BeTrue();
        coordinator.Installed!.HighestCatalogVersion.Should().Be(5);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
    }

    [Fact]
    public async Task A_preview_that_throws_is_a_failed_preview_not_a_crash()
    {
        _service.NextPreview = _ => throw new InvalidOperationException("boom");
        using var coordinator = CreateOnPreview();

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        VerifySaved("Stable");
        coordinator.LastCheck!.Outcome.Should().Be(CatalogUpdateOutcome.Failed);
        coordinator.LastCheck.Error.Should().Be("boom");
        coordinator.SwitchIncomplete.Should().BeTrue();
    }

    [Fact]
    public async Task A_failed_apply_still_saves_the_preference_and_can_be_retried()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "The download stalled.");
        using var coordinator = CreateOnPreview();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        // The check after the failed apply finds the Stable folder still behind (#53 review).
        _service.NextCheck = () => StableRemoves("Qwen-Image-2.1");

        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        VerifySaved("Stable");
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        coordinator.SwitchIncomplete.Should().BeTrue();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.LastApply!.Error.Should().Be("The download stalled.");
        coordinator.CanApply.Should().BeTrue("the Apply button is the retry");

        _service.NextApply = () => new CatalogApplyResult(CatalogSections.All, CatalogSections.None, null);
        _service.OnApply = () => WriteInstalledState(4, CatalogChannel.Stable);
        await coordinator.ApplyAsync();

        coordinator.SwitchIncomplete.Should().BeFalse();
        _service.AppliedCheck!.Channel.Should().Be(CatalogChannel.Stable);
    }

    // PR #43 review: the switch returned only after the download, so the app check (which follows
    // the same channel) waited minutes on a slow connection. The choice is saved before the
    // download; that is when the switch is done.
    [Fact]
    public async Task A_switch_returns_once_the_choice_is_saved_while_the_download_runs_on()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        _service.HoldApply = new TaskCompletionSource();
        using var coordinator = CreateOnPreview();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        var confirm = coordinator.ConfirmSwitchAsync();

        (await Task.WhenAny(confirm, Task.Delay(5000))).Should().BeSameAs(confirm, "a held download must not hold the switch");
        VerifySaved("Stable");
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applying);

        _service.OnApply = null;
        WriteInstalledState(4, CatalogChannel.Stable);
        _service.HoldApply.SetResult();
        Settle(coordinator);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
    }

    // PR #43 review: the "still from" line was an in-memory flag and went with a restart while the
    // preference and the installed content still disagreed. It is read from catalog-state.json.
    [Theory]
    [InlineData(CatalogUpdateOutcome.Failed, true)]
    [InlineData(CatalogUpdateOutcome.UpdatesAvailable, true)]
    [InlineData(CatalogUpdateOutcome.RequiresNewerSoftware, true)]
    [InlineData(CatalogUpdateOutcome.UpToDate, false)]
    [InlineData(CatalogUpdateOutcome.OverrideActive, false)]
    public async Task An_incomplete_switch_survives_a_restart(CatalogUpdateOutcome outcome, bool incomplete)
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(6, CatalogChannel.Preview);
        _service.NextCheck = () => CatalogChecks.Outcome(outcome);
        using var coordinator = Create();          // a fresh process: no switch ran in it

        await coordinator.CheckAsync();

        coordinator.SwitchIncomplete.Should().Be(incomplete);
    }

    // PR #43 review: any preview that was not UpToDate marked the switch incomplete, even back to
    // the channel whose content is installed: "You follow Preview. ... still from Preview".
    [Fact]
    public async Task Switching_back_to_the_channel_already_installed_is_complete_even_offline()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Preview);
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline") with { Channel = channel };
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        VerifySaved("Preview");
        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    // Every state written before this build (SDK 2.0.0) records no channel per section, so the
    // state cannot say where the content came from. A switch that did not land in this process is
    // still known; it is all that is claimed, and it ends with a current check or a landed apply.
    [Fact]
    public async Task A_failed_switch_on_a_state_without_recorded_channels_is_incomplete_for_this_run()
    {
        _saved.CatalogChannel = "Preview";
        WriteInstalledState(6);
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline") with { Channel = channel };
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        VerifySaved("Stable");
        coordinator.SwitchIncomplete.Should().BeTrue();

        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate);
        await coordinator.CheckAsync();
        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    [Fact]
    public async Task A_state_without_recorded_channels_is_not_called_incomplete_without_a_failed_switch()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(6);
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline");
        using var coordinator = Create();          // a restart after the failed switch above

        await coordinator.CheckAsync();

        coordinator.SwitchIncomplete.Should().BeFalse("unknown provenance is never a mismatch on its own");
    }

    [Fact]
    public async Task A_landed_apply_ends_an_incomplete_switch_on_a_state_without_recorded_channels()
    {
        _saved.CatalogChannel = "Preview";
        WriteInstalledState(6);
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "stalled");
        using var coordinator = Create();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        _service.NextCheck = () => StableRemoves("Qwen-Image-2.1");   // the check after the failed apply finds the folder still behind (#53)
        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);
        coordinator.SwitchIncomplete.Should().BeTrue();

        _service.NextApply = () => new CatalogApplyResult(CatalogSections.All, CatalogSections.None, null);
        _service.OnApply = () => WriteInstalledState(4, CatalogChannel.Stable);
        await coordinator.ApplyAsync();

        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    [Fact]
    public async Task An_active_override_is_never_called_incomplete()
    {
        var overrideDir = Path.Combine(_dir, "override");
        Directory.CreateDirectory(overrideDir);
        File.WriteAllText(Path.Combine(overrideDir, "catalog.json"), "{}");
        _options.LocalOverridePath = overrideDir;
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(6, CatalogChannel.Preview);
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline");
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    // PR #43 review: while a switch waited, the old channel's check still advertised an update
    // (top bar, welcome notice) and CanApply said yes to an apply that was then refused.
    [Fact]
    public async Task A_waiting_switch_advertises_no_update_and_offers_no_apply()
    {
        _service.NextCheck = () => CatalogChecks.Available(6, CatalogChannel.Preview);
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        using var coordinator = CreateOnPreview();
        await coordinator.CheckAsync();
        coordinator.UpdateAvailable.Should().BeTrue();

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        coordinator.UpdateAvailable.Should().BeFalse();
        coordinator.CanApply.Should().BeFalse();
        coordinator.ApplyBlockedReason.Should().BeNull();

        coordinator.KeepChannel();
        coordinator.UpdateAvailable.Should().BeTrue("Keep puts back what was there");
        coordinator.CanApply.Should().BeTrue();
    }

    [Fact]
    public async Task A_check_that_finds_the_catalog_current_ends_an_incomplete_switch()
    {
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline") with { Channel = channel };
        using var coordinator = CreateOnPreview();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "still offline");
        await coordinator.CheckAsync();
        coordinator.SwitchIncomplete.Should().BeTrue("a retry that fails again changes nothing");

        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate);
        await coordinator.CheckAsync();
        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    // ----- PR #43 review round 2 -----

    // An up-to-date check applies nothing, so catalog-state.json keeps the channel the content
    // first came from. Content two channels share was "still from Preview" on every offline launch
    // after a switch to Stable that had nothing to download.
    [Fact]
    public async Task A_switch_with_nothing_to_download_stays_complete_on_an_offline_restart()
    {
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.None, null);
        using (var coordinator = CreateOnPreview())
        {
            await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
            SpinWait.SpinUntil(() => !coordinator.SwitchIncomplete, 10_000).Should().BeTrue("confirmed in the background (round 5)");
        }

        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline");
        using var restarted = Create();
        await restarted.CheckAsync();

        restarted.Channel.Should().Be(CatalogChannel.Stable);
        restarted.SwitchIncomplete.Should().BeFalse("Stable found this content current; the state still says Preview");
    }

    // A first launch seeds from the embedded pack, recorded as Stable. Following Preview, the
    // first check found it current, and the next offline launch called it a failed switch.
    [Fact]
    public async Task An_embedded_seed_found_current_on_the_followed_channel_is_never_a_failed_switch()
    {
        _saved.CatalogChannel = "Preview";
        var seeded = new SectionState(5, "abc", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Stable, Origin = SectionOrigin.Embedded };
        new LocalCatalogState { Workloads = seeded, Workflows = seeded }.Save(_options.InstalledCatalogPath);
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = CatalogChannel.Preview };
        using (var coordinator = Create())
        {
            await coordinator.CheckAsync();
            coordinator.SwitchIncomplete.Should().BeFalse();
        }

        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline") with { Channel = CatalogChannel.Preview };
        using var restarted = Create();
        await restarted.CheckAsync();

        restarted.SwitchIncomplete.Should().BeFalse();
    }

    [Fact]
    public async Task A_confirmation_covers_only_the_content_it_saw()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Preview);
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate);
        using (var coordinator = Create()) await coordinator.CheckAsync();

        WriteInstalledState(6, CatalogChannel.Preview);   // applied from Preview since, by another run
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline");
        using var restarted = Create();
        await restarted.CheckAsync();

        restarted.SwitchIncomplete.Should().BeTrue();
        restarted.SwitchIncompleteReason.Should().Be("The installed catalog is still from Preview (v6).");
    }

    [Fact]
    public async Task An_unreadable_confirmations_file_is_no_confirmations()
    {
        File.WriteAllText(ConfirmationsPath, "{ not json");
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Preview);
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline");
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.SwitchIncomplete.Should().BeTrue();

        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate);
        await coordinator.CheckAsync();
        coordinator.SwitchIncomplete.Should().BeFalse("the file is written again from the check");
    }

    // The fallback for a state that records no channel: a failed switch away from Preview and a
    // failed switch back. Nothing ever left Preview.
    [Fact]
    public async Task Switching_back_over_an_unrecorded_state_is_complete_even_offline()
    {
        _saved.CatalogChannel = "Preview";
        WriteInstalledState(6);
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline") with { Channel = channel };
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        coordinator.SwitchIncomplete.Should().BeTrue();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        (coordinator.Channel, _saved.CatalogChannel).Should().Be((CatalogChannel.Preview, "Preview"));
        coordinator.SwitchIncomplete.Should().BeFalse("nothing ever left Preview");

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        coordinator.SwitchIncompleteReason.Should().Be("The installed catalog (v6) is not from Stable yet.");
    }

    // A 2.0.0 state, a switch whose apply landed only the workloads: one section records Stable,
    // the other records nothing. Each section is judged on its own.
    [Fact]
    public async Task A_partial_apply_over_an_unrecorded_state_names_the_workflows_left_behind()
    {
        _saved.CatalogChannel = "Preview";
        WriteInstalledState(5);
        var workflows = LocalCatalogState.Load(_options.InstalledCatalogPath).Workflows;
        _service.NextPreview = _ => CatalogChecks.Available(4, CatalogChannel.Stable, workloads: [CatalogChecks.WorkloadAdded("Krea-2-Turbo", "V1.0")]);
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.Workloads, CatalogSections.Workflows, "workflows failed");
        _service.OnApply = () => new LocalCatalogState
        {
            Workloads = new SectionState(4, "def", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Stable },
            Workflows = workflows,
        }.Save(_options.InstalledCatalogPath);
        using var coordinator = Create();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        Settle(coordinator);

        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline");
        await coordinator.CheckAsync();             // Retry: the apply's failure line is gone

        coordinator.SwitchIncomplete.Should().BeTrue();
        coordinator.SwitchIncompleteReason.Should().Be("The installed workflows (v5) are not from Stable yet.");
    }

    // The switch returns once the choice is saved; the download it started is not the caller's.
    [Fact]
    public async Task Cancelling_the_switch_call_after_it_returned_does_not_cancel_the_download()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        _service.HoldApply = new TaskCompletionSource();
        using var coordinator = CreateOnPreview();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        using var page = new CancellationTokenSource();

        await coordinator.ConfirmSwitchAsync(page.Token);
        page.Cancel();                              // the page goes away; the download it started does not

        WriteInstalledState(4, CatalogChannel.Stable);
        _service.HoldApply.SetResult();
        Settle(coordinator);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
    }

    [Fact]
    public async Task A_switch_during_an_install_saves_the_preference_and_holds_the_apply()
    {
        var plan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = new InstallationConfiguration { Name = "Krea-2-Turbo" } });
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _session.SetupGet(s => s.Plan).Returns(plan);
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        _service.NextCheck = () => StableRemoves("Qwen-Image-2.1");   // the check of the folder now followed, while the apply is held (#53)
        using var coordinator = CreateOnPreview();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        VerifySaved("Stable");
        _service.ApplyCalls.Should().Be(0, "never swap content under a running plan");
        // The held switch checks the folder now followed in the background (#53); the button follows that check.
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();
        coordinator.ApplyBlockedReason.Should().Be("It can be applied once Krea-2-Turbo has finished.");
        coordinator.SwitchIncomplete.Should().BeTrue();

        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
        await coordinator.ApplyAsync();
        _service.ApplyCalls.Should().Be(1);
    }

    [Fact]
    public async Task Checks_applies_and_other_switches_are_refused_while_a_switch_waits_for_an_answer()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        using var coordinator = CreateOnPreview();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        var pending = coordinator.PendingSwitch;

        await coordinator.CheckAsync();
        await coordinator.ApplyAsync();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        _service.CheckCalls.Should().Be(0);
        _service.ApplyCalls.Should().Be(0);
        _service.PreviewedChannels.Should().HaveCount(1);
        coordinator.PendingSwitch.Should().BeSameAs(pending);
    }

    [Fact]
    public async Task Confirming_or_keeping_without_a_pending_switch_does_nothing()
    {
        using var coordinator = CreateOnPreview();

        await coordinator.ConfirmSwitchAsync();
        coordinator.KeepChannel();

        VerifyNothingSaved();
        _service.ApplyCalls.Should().Be(0);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Idle);
    }

    // Applied, as after an earlier apply: the phase a switch that applies nothing passes back to.
    private async Task<CatalogUpdateCoordinator> AppliedOnPreviewAsync()
    {
        _service.NextCheck = () => CatalogChecks.Available(6, CatalogChannel.Preview);
        var coordinator = CreateOnPreview();
        await coordinator.CheckAsync();
        await coordinator.ApplyAsync();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.ContentGeneration.Should().Be(1);
        return coordinator;
    }

    [Fact]
    public async Task A_kept_switch_from_applied_does_not_count_as_changed_content()
    {
        // The phase goes Applied -> Checking -> Applied; nothing landed (PR #44 review).
        using var coordinator = await AppliedOnPreviewAsync();
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        coordinator.PendingSwitch.Should().NotBeNull();

        coordinator.KeepChannel();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.ContentGeneration.Should().Be(1);
        _service.ApplyCalls.Should().Be(1, "only the earlier apply");
    }

    [Fact]
    public async Task A_switch_whose_save_fails_from_applied_does_not_count_as_changed_content()
    {
        using var coordinator = await AppliedOnPreviewAsync();
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("settings.json is locked"));
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        var confirm = () => coordinator.ConfirmSwitchAsync();

        await confirm.Should().ThrowAsync<IOException>();
        coordinator.ContentGeneration.Should().Be(1);
        _service.ApplyCalls.Should().Be(1, "only the earlier apply");
    }

    [Fact]
    public async Task A_failed_save_on_switch_changes_nothing_and_propagates()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1");
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("settings.json is locked"));
        using var coordinator = CreateOnPreview();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        var confirm = () => coordinator.ConfirmSwitchAsync();

        await confirm.Should().ThrowAsync<IOException>();
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        _service.ApplyCalls.Should().Be(0);
        coordinator.PendingSwitch.Should().BeNull();
        await coordinator.CheckAsync();
        _service.CheckCalls.Should().Be(1, "a failed save must not leave the coordinator stuck in a switch");
    }

    [Fact]
    public async Task Switching_to_the_channel_already_followed_does_nothing()
    {
        using var coordinator = CreateOnPreview();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        _service.PreviewedChannels.Should().BeEmpty();
        VerifyNothingSaved();
    }

    [Fact]
    public async Task A_switch_under_an_environment_override_saves_but_previews_and_applies_nothing()
    {
        _environment = "stable";
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        _saved.CatalogChannel.Should().Be("Preview");
        (coordinator.Channel, coordinator.ChannelSource).Should().Be((CatalogChannel.Stable, CatalogChannelSource.Environment));
        _service.PreviewedChannels.Should().BeEmpty("the environment decides what is installed; previewing another channel would be a lie");
        _service.ApplyCalls.Should().Be(0);
    }

    [Fact]
    public async Task A_switch_is_refused_while_a_check_is_running()
    {
        _service.HoldCheck = new TaskCompletionSource();
        using var coordinator = Create();
        var check = coordinator.CheckAsync();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        VerifyNothingSaved();
        _service.PreviewedChannels.Should().BeEmpty();
        _service.HoldCheck.SetResult();
        await check;
    }

    // ----- session link -----

    [Fact]
    public void An_install_starting_or_finishing_re_raises_changed_once_per_flip()
    {
        using var coordinator = Create();
        var raised = 0;
        coordinator.Changed += () => raised++;

        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _session.Raise(s => s.Changed += null);
        _session.Raise(s => s.Changed += null);   // progress ticks: same state, no re-raise
        raised.Should().Be(1);

        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
        _session.Raise(s => s.Changed += null);
        raised.Should().Be(2);
    }

    [Fact]
    public void Disposing_unsubscribes_from_the_session()
    {
        var coordinator = Create();
        coordinator.Dispose();
        _session.VerifyRemove(s => s.Changed -= It.IsAny<Action>(), Times.Once);
    }

    // ----- review fixes (task 4 re-review) -----

    [Fact]
    public async Task A_throwing_Changed_subscriber_does_not_fault_the_check()
    {
        using var coordinator = Create();
        var secondRan = false;
        coordinator.Changed += () => throw new InvalidOperationException("boom");
        coordinator.Changed += () => secondRan = true;

        await coordinator.CheckAsync();

        secondRan.Should().BeTrue();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
    }

    [Fact]
    public async Task A_check_started_during_a_channel_switch_is_refused_until_the_switch_finishes()
    {
        var saveGate = new TaskCompletionSource();
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
                 .Returns(async (UserSettings s, CancellationToken _) => { await saveGate.Task; return s; });
        using var coordinator = Create();

        var switching = coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        await coordinator.CheckAsync();

        _service.CheckCalls.Should().Be(0);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Idle);

        saveGate.SetResult();
        await switching;
        await coordinator.CheckAsync();

        _service.CheckCalls.Should().Be(1);
        _options.Channel.Should().Be(CatalogChannel.Preview);
    }

    [Fact]
    public async Task A_check_during_the_read_after_a_switch_that_applied_nothing_still_runs()
    {
        // The preview failed, so the switch applies nothing and reads the catalog now followed in the
        // background (an extraction, when it seeds a channel folder). "Retry" clicked meanwhile has to
        // check: the read runs none, and the page would go on showing the failed preview.
        using var readGate = new ManualResetEventSlim();
        _catalog.SetupGet(c => c.State).Returns(() => { readGate.Wait(); return new LocalCatalogState(); });
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline") with { Channel = channel };
        using var coordinator = Create();
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        var retry = coordinator.CheckAsync();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checking, "the page shows the retry as running");
        readGate.Set();
        await retry;

        _service.CheckCalls.Should().Be(1);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.LastCheck!.Outcome.Should().Be(CatalogUpdateOutcome.UpToDate);
    }

    [Fact]
    public async Task A_read_left_over_from_an_earlier_switch_does_not_describe_the_channel_followed_now()
    {
        // Switched to Preview offline, and back to Stable while Preview's folder was still being seeded.
        using var firstReadStarted = new ManualResetEventSlim();
        using var firstReadGate = new ManualResetEventSlim();
        var reads = 0;
        var previewState = State(7, CatalogChannel.Preview);
        var stableState = State(3, CatalogChannel.Stable);
        _catalog.SetupGet(c => c.State).Returns(() =>
        {
            if (Interlocked.Increment(ref reads) > 1) return stableState;
            firstReadStarted.Set();
            firstReadGate.Wait();
            return previewState;
        });
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline") with { Channel = channel };
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        firstReadStarted.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        // A check runs after the second read, so both have raised Changed: the next raise is the first read's.
        await coordinator.CheckAsync();
        coordinator.Installed.Should().BeSameAs(stableState);

        using var firstReadEnded = new ManualResetEventSlim();
        coordinator.Changed += firstReadEnded.Set;
        firstReadGate.Set();
        firstReadEnded.Wait(TimeSpan.FromSeconds(10)).Should().BeTrue();

        coordinator.Installed.Should().BeSameAs(stableState);
    }

    [Fact]
    public async Task A_transient_settings_read_failure_does_not_permanently_pin_the_channel_to_stable()
    {
        _settings.SetupSequence(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>()))
                 .ThrowsAsync(new IOException("locked"))
                 .ReturnsAsync(new UserSettings { UserName = "tester", CatalogChannel = "Preview" });
        using var coordinator = Create();

        await coordinator.CheckAsync();
        coordinator.ChannelSource.Should().Be(CatalogChannelSource.Default);

        await coordinator.CheckAsync();

        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.ChannelSource.Should().Be(CatalogChannelSource.Setting);
    }

    // ----- apply catalog updates automatically (#36) -----

    private CatalogUpdateCoordinator WithUpdateOnStartup(bool automatic)
    {
        WriteInstalledState(3);
        _service.NextCheck = () => CatalogChecks.Available(4);
        _saved.ApplyCatalogUpdatesAutomatically = automatic;
        return Create();
    }

    [Fact]
    public async Task On_and_idle_the_startup_check_applies_the_update_it_finds_like_a_manual_apply()
    {
        _saved.CatalogChannel = "Preview";
        using var coordinator = WithUpdateOnStartup(automatic: true);
        _service.NextCheck = () => CatalogChecks.Available(4, CatalogChannel.Preview);
        _service.OnApply = () => WriteInstalledState(4);

        await coordinator.CheckAtStartupAsync();
        Settle(coordinator);

        coordinator.AutoApply.Should().BeTrue();
        _service.ApplyCalls.Should().Be(1);
        _service.AppliedSections.Should().Be(CatalogSections.All);
        _options.Channel.Should().Be(CatalogChannel.Preview, "the channel the app follows");
        _service.AppliedCheck!.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.LastApply.Should().Be(new CatalogApplyResult(CatalogSections.All, CatalogSections.None, null));
        coordinator.LastApplyAutomatic.Should().BeTrue();
        coordinator.ContentGeneration.Should().Be(1);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(4);
    }

    [Fact]
    public async Task Off_the_startup_check_only_checks_and_offers_the_apply()
    {
        using var coordinator = WithUpdateOnStartup(automatic: false);

        await coordinator.CheckAtStartupAsync();

        coordinator.AutoApply.Should().BeFalse();
        _service.ApplyCalls.Should().Be(0);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.CanApply.Should().BeTrue("the banner and the Apply button stay");
    }

    [Fact]
    public async Task On_the_startup_check_applies_nothing_while_an_install_runs()
    {
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        using var coordinator = WithUpdateOnStartup(automatic: true);

        await coordinator.CheckAtStartupAsync();

        _service.ApplyCalls.Should().Be(0);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.UpdateAvailable.Should().BeTrue("the update is still offered once the install has finished");
    }

    [Fact]
    public async Task A_failed_automatic_apply_leaves_the_same_state_as_a_failed_manual_apply()
    {
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "sha256 mismatch");
        using var manual = WithUpdateOnStartup(automatic: false);
        await manual.CheckAtStartupAsync();
        await manual.ApplyAsync();

        using var automatic = WithUpdateOnStartup(automatic: true);
        await automatic.CheckAtStartupAsync();
        Settle(automatic);

        _service.ApplyCalls.Should().Be(2);
        (automatic.Phase, automatic.LastApply, automatic.UpdateAvailable, automatic.CanApply, automatic.ContentGeneration, automatic.Installed!.HighestCatalogVersion)
            .Should().Be((manual.Phase, manual.LastApply, manual.UpdateAvailable, manual.CanApply, manual.ContentGeneration, manual.Installed!.HighestCatalogVersion));
        automatic.Phase.Should().Be(CatalogUpdatePhase.Checked);
        automatic.CanApply.Should().BeTrue("a failed automatic apply offers the manual Apply");
        automatic.Installed!.HighestCatalogVersion.Should().Be(3, "the installed catalog stays in place");
    }

    [Fact]
    public async Task A_thrown_automatic_apply_is_reported_and_offers_the_manual_apply()
    {
        _service.ApplyFailure = new InvalidOperationException("download: unexpected");
        using var coordinator = WithUpdateOnStartup(automatic: true);

        await coordinator.CheckAtStartupAsync();
        Settle(coordinator);

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.LastApply!.Error.Should().Be("download: unexpected");
        coordinator.CanApply.Should().BeTrue();
    }

    [Fact]
    public async Task An_unreadable_settings_file_applies_nothing_automatically()
    {
        WriteInstalledState(3);
        _service.NextCheck = () => CatalogChecks.Available(4);
        _settings.Setup(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("locked"));
        using var coordinator = Create();

        await coordinator.CheckAtStartupAsync();

        coordinator.AutoApply.Should().BeFalse("off is the default");
        _service.ApplyCalls.Should().Be(0);
        coordinator.CanApply.Should().BeTrue();
    }

    [Fact]
    public async Task The_startup_check_does_not_wait_for_the_automatic_download()
    {
        // An install started while the automatic apply runs is not held by it (nothing in the
        // session waits on the coordinator), and the startup check itself returns once the
        // download has started, like a manual apply's click.
        _service.HoldApply = new TaskCompletionSource();
        using var coordinator = WithUpdateOnStartup(automatic: true);

        await coordinator.CheckAtStartupAsync().WaitAsync(TimeSpan.FromSeconds(5));

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applying);
        _service.HoldApply.SetResult();
        Settle(coordinator);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
    }

    [Fact]
    public async Task A_manual_apply_is_not_called_automatic_and_a_new_check_forgets_it()
    {
        _saved.ApplyCatalogUpdatesAutomatically = true;
        using var coordinator = await CheckedWithUpdateAsync();
        await coordinator.ApplyAsync();
        coordinator.LastApplyAutomatic.Should().BeFalse();

        using var automatic = WithUpdateOnStartup(automatic: true);
        await automatic.CheckAtStartupAsync();
        Settle(automatic);
        automatic.LastApplyAutomatic.Should().BeTrue();

        await automatic.CheckAsync();
        automatic.LastApplyAutomatic.Should().BeFalse();
    }

    [Fact]
    public async Task A_later_check_never_applies_automatically()
    {
        // Only the startup check: "Check for updates" and Retry show what they find and wait.
        using var coordinator = WithUpdateOnStartup(automatic: true);

        await coordinator.CheckAsync();

        _service.ApplyCalls.Should().Be(0);
        coordinator.CanApply.Should().BeTrue();
    }

    [Fact]
    public async Task Turning_the_setting_on_saves_it_and_keeps_the_channel()
    {
        _saved.CatalogChannel = "Preview";
        using var coordinator = Create();

        var saved = await coordinator.SetAutoApplyAsync(true);

        saved.Should().BeTrue();
        coordinator.AutoApply.Should().BeTrue();
        _settings.Verify(s => s.SaveAsync(It.Is<UserSettings>(u => u.ApplyCatalogUpdatesAutomatically && u.CatalogChannel == "Preview"),
            It.IsAny<CancellationToken>()), Times.Once);
        _service.ApplyCalls.Should().Be(0, "turning it on applies nothing by itself; the next start does");
    }

    [Fact]
    public async Task Turning_the_setting_off_saves_it()
    {
        _saved.ApplyCatalogUpdatesAutomatically = true;
        using var coordinator = Create();
        await coordinator.CheckAsync();
        coordinator.AutoApply.Should().BeTrue();

        (await coordinator.SetAutoApplyAsync(false)).Should().BeTrue();

        coordinator.AutoApply.Should().BeFalse();
        _saved.ApplyCatalogUpdatesAutomatically.Should().BeFalse();
    }

    [Fact]
    public async Task Switching_the_setting_is_refused_while_a_check_runs()
    {
        _service.HoldCheck = new TaskCompletionSource();
        using var coordinator = Create();
        var check = coordinator.CheckAsync();

        (await coordinator.SetAutoApplyAsync(true)).Should().BeFalse();

        VerifyNothingSaved();
        _service.HoldCheck.SetResult();
        await check;
        coordinator.AutoApply.Should().BeFalse();
    }

    [Fact]
    public async Task Switching_the_setting_is_refused_while_an_apply_runs()
    {
        _service.HoldApply = new TaskCompletionSource();
        using var coordinator = await CheckedWithUpdateAsync();
        var apply = coordinator.ApplyAsync();

        (await coordinator.SetAutoApplyAsync(true)).Should().BeFalse();

        VerifyNothingSaved();
        _service.HoldApply.SetResult();
        await apply;
    }

    [Fact]
    public async Task Switching_the_setting_is_refused_while_a_channel_switch_waits_for_an_answer()
    {
        WriteInstalledState(5);
        _service.NextPreview = channel => CatalogChecks.Available(4, channel);
        using var coordinator = Create();
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        coordinator.PendingSwitch.Should().NotBeNull();

        (await coordinator.SetAutoApplyAsync(true)).Should().BeFalse();

        VerifyNothingSaved();
    }

    [Fact]
    public async Task A_failed_save_of_the_setting_changes_nothing_and_propagates()
    {
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>())).ThrowsAsync(new IOException("read-only"));
        using var coordinator = Create();

        var act = () => coordinator.SetAutoApplyAsync(true);

        await act.Should().ThrowAsync<IOException>();
        coordinator.AutoApply.Should().BeFalse();

        // And the next attempt is not refused as "in progress".
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>())).ReturnsAsync((UserSettings s, CancellationToken _) => s);
        (await coordinator.SetAutoApplyAsync(true)).Should().BeTrue();
    }

    [Fact]
    public async Task A_check_that_reads_the_settings_while_the_setting_is_saved_does_not_undo_it()
    {
        // The file says "off" until the save completes; a check in between reads that.
        var persisted = false;
        var saveGate = new TaskCompletionSource();
        _settings.Setup(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>()))
                 .ReturnsAsync(() => new UserSettings { UserName = "tester", ApplyCatalogUpdatesAutomatically = persisted });
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
                 .Returns(async (UserSettings s, CancellationToken _) => { await saveGate.Task; persisted = s.ApplyCatalogUpdatesAutomatically; return s; });
        using var coordinator = Create();

        var saving = coordinator.SetAutoApplyAsync(true);
        await coordinator.CheckAsync();
        saveGate.SetResult();
        (await saving).Should().BeTrue();

        coordinator.AutoApply.Should().BeTrue();
        await coordinator.CheckAsync();
        coordinator.AutoApply.Should().BeTrue();
    }

    [Fact]
    public async Task A_channel_switch_is_refused_while_the_setting_is_saved()
    {
        // Both write user_settings.json; one at a time, so neither save overwrites the other.
        var saveGate = new TaskCompletionSource();
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
                 .Returns(async (UserSettings s, CancellationToken _) => { await saveGate.Task; return s; });
        using var coordinator = Create();

        var saving = coordinator.SetAutoApplyAsync(true);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        _service.PreviewedChannels.Should().BeEmpty();
        saveGate.SetResult();
        await saving;
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
    }

    // ----- per-app notices (#53) -----
    // The catalog is shared with the DiffusionNexus app. Every check is filtered for the installer's
    // audience, so the page announces only changes to the workloads it shows.

    [Fact]
    public async Task A_release_that_changes_nothing_for_the_installer_is_not_announced()
    {
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Stable,
            [CatalogChecks.WorkloadAdded("Qwen-Image-2512", "V1.0")], [CatalogChecks.WorkflowAdded("Qwen edit", "V1.0", "Qwen-Image-2512")])
            .Targeting(WorkloadTargetType.DiffusionNexusCore);
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.LastCheck!.Outcome.Should().Be(CatalogUpdateOutcome.UpdatesAvailable, "the folder is behind; the release is still a full snapshot");
        coordinator.LastCheck.HasChanges.Should().BeFalse();
        coordinator.LastCheck.Workloads.Should().BeEmpty();
        coordinator.LastCheck.Workflows.Should().BeEmpty();
        coordinator.UpdateAvailable.Should().BeFalse();
        coordinator.CanApply.Should().BeFalse();
    }

    [Fact]
    public async Task A_release_that_changes_nothing_for_the_installer_is_still_applied_automatically()
    {
        using var coordinator = WithUpdateOnStartup(automatic: true);
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Qwen-Image-2512", "V1.0")])
            .Targeting(WorkloadTargetType.DiffusionNexusCore);
        _service.OnApply = () => WriteInstalledState(7);

        await coordinator.CheckAtStartupAsync();
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(1, "full snapshots: the folder both apps read stays current");
        coordinator.LastApplyAutomatic.Should().BeTrue();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(7);
    }

    [Fact]
    public async Task A_release_for_the_installer_is_announced_with_only_its_rows()
    {
        // Two workloads, one per app, built by hand so the index can differ per row.
        var krea = CatalogChecks.WorkloadUpdated("Krea-2-Turbo", "V1.0", "V1.1");
        var qwen = CatalogChecks.WorkloadAdded("Qwen-Image-2512", "V1.0");
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Stable, [krea, qwen]) with
        {
            Index = new CatalogAudienceIndex(new Dictionary<Guid, WorkloadAudienceInfo>
            {
                [krea.Id] = new(WorkloadTargetType.Installer, true),
                [qwen.Id] = new(WorkloadTargetType.DiffusionNexusCore, true),
            }, new Dictionary<Guid, IReadOnlyList<Guid>>()),
        };
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.UpdateAvailable.Should().BeTrue();
        coordinator.LastCheck!.Workloads.Should().ContainSingle().Which.Name.Should().Be("Krea-2-Turbo");
    }

    [Fact]
    public async Task A_check_without_targets_counts_for_the_installer()
    {
        _service.NextCheck = () => CatalogChecks.Available(4, CatalogChannel.Stable);   // Index empty: a manifest packed before 2.3.0
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.UpdateAvailable.Should().BeTrue();
        coordinator.LastCheck!.Workloads.Should().ContainSingle();
    }

    [Fact]
    public async Task A_release_that_changes_only_shared_files_is_announced()
    {
        _service.NextCheck = () => CatalogChecks.Available(4, CatalogChannel.Stable, workloads: [], workflows: []);
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.UpdateAvailable.Should().BeTrue("repositories.json and wheels.json belong to every app");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_draft_installer_workload_counts_only_in_a_build_that_shows_drafts(bool includeDrafts)
    {
        _service.NextCheck = () => CatalogChecks.Available(4, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Draft", "V1.0")])
            .Targeting(WorkloadTargetType.Installer, released: false);
        using var coordinator = Create(includeDrafts);

        await coordinator.CheckAsync();

        coordinator.UpdateAvailable.Should().Be(includeDrafts);
    }

    [Fact]
    public async Task The_apply_gets_the_check_with_its_whole_release()
    {
        _service.NextCheck = () => CatalogChecks.Available(4, CatalogChannel.Stable).Targeting(WorkloadTargetType.Installer);
        using var coordinator = Create();
        await coordinator.CheckAsync();

        await coordinator.ApplyAsync();
        Settle(coordinator);

        _service.AppliedCheck.Should().BeSameAs(coordinator.LastCheck);
        _service.AppliedCheck!.Unfiltered.Should().NotBeNull();
        _service.AppliedCheck.Remote!.CatalogVersion.Should().Be(4);
    }

    [Fact]
    public async Task A_switch_warns_only_about_installer_workloads()
    {
        _service.NextPreview = _ => StableRemoves("Qwen-Image-2.1").Targeting(WorkloadTargetType.DiffusionNexusCore);
        using var coordinator = CreateOnPreview();
        _service.OnApply = () => WriteInstalledState(4, CatalogChannel.Stable);

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull("the removal is the other app's");
        _service.PreviewedSwitches.Should().Equal((CatalogChannel.Preview, CatalogChannel.Stable));
        _service.ApplyCalls.Should().Be(1);
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
    }

    // ----- a switch fills the target channel's folder (#53) -----

    [Fact]
    public async Task A_same_content_switch_during_an_install_holds_the_apply_and_is_incomplete()
    {
        var plan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = new InstallationConfiguration { Name = "Krea-2-Turbo" } });
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _session.SetupGet(s => s.Plan).Returns(plan);
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline");   // the check of the folder now followed fails too
        _saved.CatalogChannel = "Preview";
        var options = Shared();
        State(5, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        using var coordinator = Create(options);
        await coordinator.CheckAsync();   // Installed: the Preview folder

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        VerifySaved("Stable");
        _service.ApplyCalls.Should().Be(0, "never swap content under a running plan");
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        coordinator.SwitchIncomplete.Should().BeTrue("nothing could check the Stable folder; what the app knows is still Preview's content");
        coordinator.UpdateAvailable.Should().BeFalse();

        // Retry is a check of the followed channel; the state written by the apply ends the incomplete switch.
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
        _service.NextCheck = () => CatalogChecks.Available(5, CatalogChannel.Stable);
        _service.OnApply = () => State(5, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        await coordinator.CheckAsync();
        await coordinator.ApplyAsync();
        Settle(coordinator);
        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    [Fact]
    public async Task After_a_switch_installed_describes_the_folder_now_read()
    {
        // Shared folders (no InstalledCatalogPath): Stable at v4, Preview at v6, the installer on Stable.
        var options = new CatalogOptions { SharedRoot = Path.Combine(_dir, "shared"), Channel = CatalogChannel.Stable };
        State(4, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        State(6, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        using var coordinator = new CatalogUpdateCoordinator(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false), confirmations: new CatalogChannelConfirmations(ConfirmationsPath));
        await coordinator.CheckAsync();
        coordinator.Installed!.HighestCatalogVersion.Should().Be(4);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        options.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(6, "the Catalog row describes the folder the app reads now");
        coordinator.SwitchIncomplete.Should().BeFalse();
        coordinator.ContentGeneration.Should().Be(1, "the app reads another folder now, though nothing was downloaded (#53 review)");
    }

    // ----- #53 whole-branch review -----

    // C1: the preview compares the target's release with the folder being left; the SDK's apply checks
    // the target folder itself. The page must show what the SDK found there, not the preview.
    [Fact]
    public async Task A_switch_whose_apply_lands_nothing_shows_the_sdk_verdict_not_the_preview()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Stable);
        _service.NextPreview = channel => CatalogChecks.Available(6, channel, [CatalogChecks.WorkloadAdded("Ernie", "V1.0")]);   // additions only: no warning
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.None, null);   // the Preview folder was current already
        _service.NextCheck = () => throw new InvalidOperationException("no check expected: the SDK just checked that folder (round 2)");
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(1);
        _service.CheckCalls.Should().Be(0, "Applied = None on a switch preview is the SDK's verdict that the folder is current");
        coordinator.LastCheck!.Outcome.Should().Be(CatalogUpdateOutcome.UpToDate);
        coordinator.LastCheck.Remote!.CatalogVersion.Should().Be(6);
        coordinator.LastCheck.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.UpdateAvailable.Should().BeFalse("otherwise Apply is offered and applies nothing, forever");
        coordinator.CanApply.Should().BeFalse();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
    }

    // Round 3: after a failed switch apply the preview stays. Applying it again is the retry (the SDK
    // re-checks the target folder), and no second manifest fetch doubles the error.
    [Fact]
    public async Task A_failed_switch_apply_keeps_its_error_and_the_preview_so_apply_is_the_retry()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Stable);
        _service.NextPreview = channel => CatalogChecks.Available(6, channel, [CatalogChecks.WorkloadAdded("Ernie", "V1.0")]);
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "The download stalled.");
        _service.NextCheck = () => throw new InvalidOperationException("no check expected");
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        coordinator.LastApply!.Error.Should().Be("The download stalled.");
        coordinator.LastCheck!.IsSwitchPreview.Should().BeTrue();
        coordinator.CanApply.Should().BeTrue("the Apply button is the retry");
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);

        _service.NextApply = () => new CatalogApplyResult(CatalogSections.All, CatalogSections.None, null);
        _service.OnApply = () => WriteInstalledState(6, CatalogChannel.Preview);
        await coordinator.ApplyAsync();
        Settle(coordinator);
        _service.AppliedCheck!.IsSwitchPreview.Should().BeTrue("the retry lets the SDK fill the target folder again");
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
    }

    // Round 4: the SDK tried to fill the target folder and failed, so the folder needs the release
    // whatever the preview said. Apply (the switch apply again) is the retry; no fetch, no guessing.
    [Fact]
    public async Task A_failed_switch_apply_of_a_same_content_preview_shows_the_error_and_offers_apply_as_the_retry()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        State(5, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel, Remote = CatalogChecks.Remote(6, channel) };
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "The download stalled.");
        _service.NextCheck = () => throw new InvalidOperationException("no check expected");
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        coordinator.LastApplyFailed.Should().BeTrue();
        coordinator.UpdateAvailable.Should().BeTrue("the SDK found the folder needs the release, download or not");
        coordinator.CanApply.Should().BeTrue();
        _service.CheckCalls.Should().Be(0);

        _service.NextApply = () => new CatalogApplyResult(CatalogSections.All, CatalogSections.None, null);
        _service.OnApply = () => State(6, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        await coordinator.ApplyAsync();
        Settle(coordinator);
        _service.AppliedCheck!.IsSwitchPreview.Should().BeTrue();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.UpdateAvailable.Should().BeFalse();
    }

    // Round 3: while the held switch checks the folder now followed, the page offered the preview's Apply
    // and a click was refused without a word.
    [Fact]
    public async Task A_held_switch_is_checking_while_it_checks_the_folder_now_followed()
    {
        var plan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = new InstallationConfiguration { Name = "Krea-2-Turbo" } });
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _session.SetupGet(s => s.Plan).Returns(plan);
        var hold = new TaskCompletionSource();
        _service.NextPreview = channel =>
        {
            _service.HoldCheck = hold;   // the preview itself is not held; the check after it is
            return StableRemoves("Qwen-Image-2.1") with { Channel = channel };
        };
        _service.NextCheck = () => StableRemoves("Qwen-Image-2.1");
        using var coordinator = CreateOnPreview();

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);   // the removal warned
        var confirming = coordinator.ConfirmSwitchAsync();              // starts the held path; the check runs on

        // Round 4: the switch returns once the choice is saved (the interface contract); the check of the
        // folder now followed runs in the background like an apply, under Checking.
        confirming.Wait(2000).Should().BeTrue("a slow manifest fetch must not hold the radios");
        SpinWait.SpinUntil(() => _service.CheckCalls == 1, 10_000).Should().BeTrue();
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checking);
        coordinator.CanApply.Should().BeFalse();

        hold.SetResult();
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();
        coordinator.ApplyBlockedReason.Should().Be("It can be applied once Krea-2-Turbo has finished.");
    }

    // Round 3: when ICatalog cannot be read, the fallback loaded the followed folder from disk -- empty
    // for a folder not seeded yet -- and the row read "not yet installed" again.
    [Fact]
    public async Task A_switch_whose_catalog_cannot_be_read_keeps_the_last_known_state()
    {
        var options = new CatalogOptions { SharedRoot = Path.Combine(_dir, "shared"), Channel = CatalogChannel.Stable };
        State(4, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        _catalog.SetupGet(c => c.State).Throws(new IOException("catalog.json is locked"));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "No such host is known.") with { Channel = channel };
        using var coordinator = new CatalogUpdateCoordinator(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false), confirmations: new CatalogChannelConfirmations(ConfirmationsPath));
        await coordinator.CheckAsync();
        coordinator.Installed!.HighestCatalogVersion.Should().Be(4);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.Installed!.HighestCatalogVersion.Should().Be(4, "an empty Preview folder is no description of what the app will read");
    }

    // Round 3: the flag that keeps other channels' confirmations was wired in DI only; the coordinator
    // decides it from its options, so a host and its tests cannot disagree.
    [Fact]
    public async Task Confirmations_under_shared_folders_keep_both_channels()
    {
        var options = new CatalogOptions { SharedRoot = Path.Combine(_dir, "shared"), Channel = CatalogChannel.Stable };
        State(4, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        var confirmations = new CatalogChannelConfirmations(ConfirmationsPath);
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate);
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        using var coordinator = new CatalogUpdateCoordinator(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false), confirmations: confirmations);
        await coordinator.CheckAsync();   // confirms Stable
        State(6, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);   // confirms Preview
        Settle(coordinator);

        confirmations.Current.Keys.Should().BeEquivalentTo([CatalogChannel.Stable, CatalogChannel.Preview]);
    }

    // Round 3: ApplyResolution bumped the generation on the ResolveChannelAsync path without a Changed,
    // so a screen built under the old folder was not told.
    [Fact]
    public async Task Resolving_a_channel_that_changes_the_folder_raises_changed()
    {
        var options = new CatalogOptions { SharedRoot = Path.Combine(_dir, "shared"), Channel = CatalogChannel.Stable };
        _saved.CatalogChannel = "Preview";
        using var coordinator = new CatalogUpdateCoordinator(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false), confirmations: new CatalogChannelConfirmations(ConfirmationsPath));
        var raised = 0;
        coordinator.Changed += () => raised++;

        await coordinator.ResolveChannelAsync();

        coordinator.ContentGeneration.Should().Be(1);
        raised.Should().Be(1);

        await coordinator.ResolveChannelAsync();
        raised.Should().Be(1, "nothing changed the second time");
    }

    // C2: a switch held or failed, the target folder seeded from the embedded catalog, and the release
    // differs from the seed only in the other app's workloads. Retry alone would check forever.
    [Fact]
    public async Task An_incomplete_switch_offers_the_release_that_completes_it_even_when_its_changes_are_the_other_apps()
    {
        var plan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = new InstallationConfiguration { Name = "Krea-2-Turbo" } });
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _session.SetupGet(s => s.Plan).Returns(plan);
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "offline");   // the held switch cannot check the Stable folder either
        _saved.CatalogChannel = "Preview";
        var options = Shared();
        State(5, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        using var coordinator = Create(options);
        await coordinator.CheckAsync();
        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();
        coordinator.SwitchIncomplete.Should().BeTrue();

        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
        _service.NextCheck = () => CatalogChecks.Available(5, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Qwen-Image-2512", "V1.0")])
            .Targeting(WorkloadTargetType.DiffusionNexusCore);
        await coordinator.CheckAsync();

        coordinator.LastCheck!.HasChanges.Should().BeFalse();
        coordinator.UpdateAvailable.Should().BeTrue("the release completes the switch the user asked for");
        coordinator.CanApply.Should().BeTrue();

        _service.OnApply = () => State(5, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        await coordinator.ApplyAsync();
        Settle(coordinator);
        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    // I1: a switch that starts no apply (the preview failed) into a folder that does not exist yet.
    // The app reads the embedded seed from then on; the row and the "still from" line must say so.
    [Fact]
    public async Task A_failed_preview_into_a_missing_folder_describes_the_seed_the_app_reads()
    {
        var options = new CatalogOptions { SharedRoot = Path.Combine(_dir, "shared"), Channel = CatalogChannel.Stable };
        State(4, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        _catalog.SetupGet(c => c.State).Returns(State(5, CatalogChannel.Stable));   // what the SDK seeds into the Preview folder on the first read
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "No such host is known.") with { Channel = channel };
        using var coordinator = new CatalogUpdateCoordinator(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false), confirmations: new CatalogChannelConfirmations(ConfirmationsPath));

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        // The read (a seed) runs on after the switch returned (round 5).
        SpinWait.SpinUntil(() => coordinator.Installed?.HighestCatalogVersion == 5, 10_000).Should().BeTrue("the seed is what the app reads now");
        coordinator.SwitchIncompleteReason.Should().Be("The installed catalog is still from Stable (v5).");
    }

    // Round 1: the channel is resolved in more places than the switch (startup, a re-read after a locked
    // settings file). Under shared folders each of them moves FileCatalog to another folder.
    [Fact]
    public async Task Resolving_a_saved_channel_under_shared_folders_counts_as_changed_content()
    {
        var options = new CatalogOptions { SharedRoot = Path.Combine(_dir, "shared"), Channel = CatalogChannel.Stable };
        _saved.CatalogChannel = "Preview";
        using var coordinator = new CatalogUpdateCoordinator(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false), confirmations: new CatalogChannelConfirmations(ConfirmationsPath));

        await coordinator.CheckAsync();

        options.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.ContentGeneration.Should().Be(1, "a screen built before the resolution read the Stable folder");

        await coordinator.CheckAsync();
        coordinator.ContentGeneration.Should().Be(1, "resolving the same channel again changes nothing");
    }

    // Round 1: a switch whose apply landed everything needs no further check -- the SDK applied a fresh
    // check of that folder -- and a failed one would have read "Catalog updated to v." (no Remote).
    [Fact]
    public async Task A_switch_apply_that_landed_everything_keeps_the_preview_and_runs_no_further_check()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Stable);
        _service.NextPreview = channel => CatalogChecks.Available(6, channel, [CatalogChecks.WorkloadAdded("Ernie", "V1.0")]);
        _service.NextCheck = () => throw new InvalidOperationException("no check expected");
        _service.OnApply = () => WriteInstalledState(6, CatalogChannel.Preview);
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        _service.CheckCalls.Should().Be(0);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.LastCheck!.Remote!.CatalogVersion.Should().Be(6, "the outcome line names the landed version");
    }

    // Round 2: a switch held by a running install kept the cross-folder preview; with "up to date" or
    // app-only rows nothing ever applied it, so the target folder was never checked or filled.
    [Fact]
    public async Task A_switch_held_by_an_install_checks_the_folder_now_followed_so_the_apply_can_resume()
    {
        var plan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = new InstallationConfiguration { Name = "Krea-2-Turbo" } });
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _session.SetupGet(s => s.Plan).Returns(plan);
        var options = new CatalogOptions { SharedRoot = Path.Combine(_dir, "shared"), Channel = CatalogChannel.Stable };
        State(4, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        _service.NextCheck = () => CatalogChecks.Available(6, CatalogChannel.Preview);   // the Preview folder itself is behind
        using var coordinator = new CatalogUpdateCoordinator(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false), confirmations: new CatalogChannelConfirmations(ConfirmationsPath));

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue("the check of the folder now followed runs on after the switch returned");

        _service.ApplyCalls.Should().Be(0, "never swap content under a running plan");
        coordinator.LastCheck!.Outcome.Should().Be(CatalogUpdateOutcome.UpdatesAvailable, "a check of the folder now followed, not the preview");
        coordinator.ApplyBlockedReason.Should().Be("It can be applied once Krea-2-Turbo has finished.");

        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
        _service.OnApply = () => State(6, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        await coordinator.ApplyAsync();
        Settle(coordinator);
        _service.ApplyCalls.Should().Be(1);
        _service.AppliedCheck!.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(6);
    }

    // Round 2: while the switch's download runs, the row showed "not yet installed" for a folder that
    // did not exist yet. The last known state stays until the real read.
    [Fact]
    public async Task During_a_switch_download_the_installed_row_keeps_the_last_known_state()
    {
        var options = new CatalogOptions { SharedRoot = Path.Combine(_dir, "shared"), Channel = CatalogChannel.Stable };
        State(4, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        _service.HoldApply = new TaskCompletionSource();
        using var coordinator = new CatalogUpdateCoordinator(_service, _catalog.Object, options, _settings.Object, _session.Object, () => _environment,
            CatalogAudience.Installer(false), confirmations: new CatalogChannelConfirmations(ConfirmationsPath));
        await coordinator.CheckAsync();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        await coordinator.ConfirmSwitchAsync();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applying);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(4, "the Stable state the app read a moment ago, not an empty Preview folder");

        _service.HoldApply.SetResult();
        Settle(coordinator);
    }

    // Round 2: the startup apply of a release with nothing for the installer failed, and the page showed
    // the error with no Apply and no Retry: only the startup check ever starts an automatic apply.
    [Fact]
    public async Task A_failed_automatic_apply_of_a_release_with_no_installer_changes_can_be_retried()
    {
        using var coordinator = WithUpdateOnStartup(automatic: true);
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Qwen-Image-2512", "V1.0")])
            .Targeting(WorkloadTargetType.DiffusionNexusCore);
        _service.NextApply = () => new CatalogApplyResult(CatalogSections.None, CatalogSections.All, "The download stalled.");

        await coordinator.CheckAtStartupAsync();
        Settle(coordinator);

        coordinator.LastApplyFailed.Should().BeTrue();
        coordinator.CanApply.Should().BeTrue("the Apply button is the retry");

        _service.NextApply = () => new CatalogApplyResult(CatalogSections.All, CatalogSections.None, null);
        _service.OnApply = () => WriteInstalledState(7);
        await coordinator.ApplyAsync();
        Settle(coordinator);
        _service.ApplyCalls.Should().Be(2);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
    }

    // Round 2: the catch path re-checked after a switch even when both sections had landed before the
    // throw -- offline, that replaced a good preview with a Failed check ("Catalog updated to v.").
    [Fact]
    public async Task A_switch_apply_that_throws_after_everything_landed_runs_no_further_check()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Stable);
        _service.NextPreview = channel => CatalogChecks.Available(6, channel, [CatalogChecks.WorkloadAdded("Ernie", "V1.0")]);
        _service.ApplyFailure = new IOException("late");
        _service.OnApply = () => WriteInstalledState(6, CatalogChannel.Preview);
        _service.NextCheck = () => throw new InvalidOperationException("no check expected");
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        _service.CheckCalls.Should().Be(0);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Applied);
        coordinator.LastCheck!.Remote!.CatalogVersion.Should().Be(6);
    }

    // Round 5: the SDK's check of a never-followed channel folder seeds it from the embedded catalog
    // before the download. A download that then throws must not count that seed as "landed".
    [Fact]
    public async Task A_switch_apply_that_throws_after_the_sdk_seeded_the_folder_does_not_count_the_seed_as_landed()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        State(4, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        _service.NextPreview = channel => CatalogChecks.Available(6, channel, [CatalogChecks.WorkloadAdded("Ernie", "V1.0")]);
        _service.ApplyFailure = new IOException("the download broke");
        _service.OnApply = () => new LocalCatalogState
        {
            Workloads = new SectionState(5, "abc", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Stable, Origin = SectionOrigin.Embedded },
            Workflows = new SectionState(5, "abc", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Stable, Origin = SectionOrigin.Embedded },
        }.Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        coordinator.LastApply!.Applied.Should().Be(CatalogSections.None, "the seed is the SDK's, not this apply's");
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        coordinator.UpdateAvailable.Should().BeTrue("Apply is the retry");
        coordinator.SwitchIncompleteReason.Should().Be("The installed catalog is still from Stable (v5).");
    }

    // Round 5: a switch apply that threw over a state that cannot be read back ran a manifest fetch
    // inside the exception handler. Unknown is treated like nothing: the preview stays as the retry.
    [Fact]
    public async Task A_switch_apply_that_throws_over_an_unreadable_state_keeps_the_preview_as_the_retry()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Stable);
        _service.NextPreview = channel => CatalogChecks.Available(6, channel, [CatalogChecks.WorkloadAdded("Ernie", "V1.0")]);
        _service.ApplyFailure = new InvalidOperationException("workflows: unexpected");
        _service.NextCheck = () => throw new InvalidOperationException("no check expected");
        using var coordinator = Create();
        var stateFile = Path.Combine(_options.InstalledCatalogPath, CatalogSchema.StateFileName);
        using var held = new FileStream(stateFile, FileMode.Open, FileAccess.Read, FileShare.None);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        _service.CheckCalls.Should().Be(0);
        coordinator.LastApplyUncertain.Should().BeTrue();
        coordinator.LastCheck!.IsSwitchPreview.Should().BeTrue();
        coordinator.CanApply.Should().BeTrue();
    }

    // Round 5: reading the catalog the app reads now (which seeds a new channel folder) ran inside the
    // awaited switch. The switch returns once the choice is saved; the read runs on.
    [Fact]
    public async Task A_switch_returns_before_the_catalog_the_app_reads_now_is_read()
    {
        var options = Shared();
        State(4, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        var gate = new TaskCompletionSource();
        _catalog.SetupGet(c => c.State).Returns(() => { gate.Task.Wait(); return State(5, CatalogChannel.Stable); });
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "No such host is known.") with { Channel = channel };
        using var coordinator = Create(options);

        var switching = coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        switching.Wait(2000).Should().BeTrue("the seed of a new channel folder must not hold the radios");
        gate.SetResult();
        SpinWait.SpinUntil(() => coordinator.Installed?.HighestCatalogVersion == 5, 10_000).Should().BeTrue();
    }

    // M3: the catch paths build Failed checks by hand; they are filtered like every other.
    [Fact]
    public async Task A_check_that_throws_still_leaves_a_filtered_check()
    {
        _service.NextCheck = () => throw new InvalidOperationException("boom");
        using var coordinator = Create();

        await coordinator.CheckAsync();

        coordinator.LastCheck!.Outcome.Should().Be(CatalogUpdateOutcome.Failed);
        coordinator.LastCheck.Audience.Should().NotBeNull();
    }

    // Round 4: one installed folder (an explicit InstalledCatalogPath; SDK 2.0-2.2 hosts) -- the preview
    // compared the target's release with that very folder, so "up to date" means there is nothing the
    // SDK could fill: the preference is saved and the content confirmed current, no apply, no fetch.
    [Fact]
    public async Task A_same_content_switch_with_one_folder_only_saves_the_preference_and_confirms_the_content()
    {
        _saved.CatalogChannel = "Stable";
        WriteInstalledState(5, CatalogChannel.Stable);
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        _service.NextApply = () => throw new InvalidOperationException("no apply expected");
        _service.NextCheck = () => throw new InvalidOperationException("no check expected");
        using var coordinator = Create();

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        _service.ApplyCalls.Should().Be(0);
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checked);
        SpinWait.SpinUntil(() => !coordinator.SwitchIncomplete, 10_000).Should().BeTrue("found current on Preview, whatever the state records (confirmed in the background, round 5)");
    }

    [Fact]
    public async Task A_folder_holding_the_embedded_seed_is_confirmed_by_the_check_after_the_switch()
    {
        // The Preview folder holds the embedded seed, stamped Stable. The check found it current on Preview.
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        State(5, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        State(5, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = CatalogChannel.Preview };
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(0);
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        coordinator.SwitchIncomplete.Should().BeFalse("found current on Preview, whatever the state records");
    }

    // ----- #56: a switch never moves a folder's version by itself -----

    /// <summary>Both channel folders hold a catalog; the installer follows Preview, and Stable's folder is at v5.</summary>
    private CatalogOptions BothFoldersOnPreview()
    {
        _saved.CatalogChannel = "Preview";
        var options = Shared(CatalogChannel.Preview);
        State(5, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        State(6, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        return options;
    }

    /// <summary>A real catalog on disk, as much of one as the manifest reads: the workloads by name.</summary>
    private static void WriteCatalog(string folder, int version, CatalogChannel channel, params string[] workloads)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, CatalogSchema.RootFileName), """{ "schemaVersion": 1 }""");
        foreach (var name in workloads)
        {
            var item = Path.Combine(folder, CatalogSchema.WorkloadsDirectory, name);
            Directory.CreateDirectory(item);
            var id = new Guid(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(name)));
            File.WriteAllText(Path.Combine(item, CatalogSchema.WorkloadFileName), $$"""{ "id": "{{id}}", "name": "{{name}}", "version": 1, "isReleaseConfig": true }""");
        }
        State(version, channel).Save(folder);
    }

    [Fact]
    public async Task Switching_back_to_a_folder_behind_its_release_applies_nothing_and_offers_the_release()
    {
        // The issue: Stable's folder at v5, Stable released v6. The switch used to land v6 in passing.
        var options = BothFoldersOnPreview();
        _service.NextCheck = () => CatalogChecks.Available(6, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        _service.ApplyCalls.Should().Be(0);
        VerifySaved("Stable");
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(5, "the row shows what that channel's folder holds");
        LocalCatalogState.Load(options.ReadFolderFor(CatalogChannel.Stable)).HighestCatalogVersion.Should().Be(5);
        coordinator.LastCheck!.IsSwitchPreview.Should().BeFalse("announced as a check of the folder followed would announce it");
        coordinator.UpdateAvailable.Should().BeTrue();
        coordinator.CanApply.Should().BeTrue();
        coordinator.SwitchIncomplete.Should().BeFalse();
    }

    [Fact]
    public async Task A_release_with_nothing_for_the_installer_stays_unannounced_across_a_switch()
    {
        // The issue's exact case: v6 changed only the DiffusionNexus app's workloads.
        var options = BothFoldersOnPreview();
        _service.NextCheck = () => CatalogChecks.Available(6, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Qwen-Image-2512", "V1.0")])
            .Targeting(WorkloadTargetType.DiffusionNexusCore);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        _service.ApplyCalls.Should().Be(0);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(5);
        coordinator.UpdateAvailable.Should().BeFalse();
    }

    [Fact]
    public async Task With_automatic_updates_on_the_folder_catches_up_as_it_would_at_startup()
    {
        var options = BothFoldersOnPreview();
        _saved.ApplyCatalogUpdatesAutomatically = true;
        _service.NextCheck = () => CatalogChecks.Available(6, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        SpinWait.SpinUntil(() => _service.ApplyCalls == 1 && coordinator.Phase == CatalogUpdatePhase.Applied, 10_000).Should().BeTrue();

        _service.AppliedCheck!.IsSwitchPreview.Should().BeFalse();
        coordinator.LastApplyAutomatic.Should().BeTrue("the page then shows what landed");
    }

    [Fact]
    public async Task Offline_a_switch_to_an_existing_folder_still_shows_what_it_holds()
    {
        var options = BothFoldersOnPreview();
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "No such host is known.");
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        _service.ApplyCalls.Should().Be(0);
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(5);
        coordinator.SwitchIncomplete.Should().BeFalse("that folder's content is Stable's");
    }

    [Fact]
    public async Task The_page_offers_nothing_until_the_folder_followed_has_been_checked()
    {
        var options = BothFoldersOnPreview();
        var hold = new TaskCompletionSource();
        _service.NextPreview = channel =>
        {
            _service.HoldCheck = hold;   // the preview itself is not held; the check after it is
            return CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        };
        _service.NextCheck = () => CatalogChecks.Available(6, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);

        var switching = coordinator.SwitchChannelAsync(CatalogChannel.Stable);

        switching.Wait(5000).Should().BeTrue("a slow manifest fetch must not hold the radios");
        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checking);
        coordinator.UpdateAvailable.Should().BeFalse();
        coordinator.CanApply.Should().BeFalse();
        coordinator.Installed!.HighestCatalogVersion.Should().Be(5);

        hold.SetResult();
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();
        coordinator.CanApply.Should().BeTrue();
    }

    // ----- #86: the warning names what the user really loses, not what a folder behind its release lacks -----

    /// <summary>The id <see cref="WriteCatalog"/> gives a workload of that name, so a release's change can name the same item.</summary>
    private static Guid IdOf(string name) => new(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(name)));

    /// <summary>The target channel's release, compared with the folder being left: what the SDK's switch preview answers.</summary>
    private static CatalogUpdateCheck Release(CatalogChannel channel, int version, params WorkloadChange[] changes) =>
        new(changes.Length > 0 ? CatalogUpdateOutcome.UpdatesAvailable : CatalogUpdateOutcome.UpToDate,
            channel, CatalogChecks.Remote(version, channel), new LocalCatalogState(), changes, [], null);

    /// <summary>The installer follows Stable, whose folder is at v7 with Krea and Wan. Preview's folder is at v6 with Krea only.</summary>
    private CatalogOptions PreviewFolderLacksWan()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 7, CatalogChannel.Stable, "Krea", "Wan");
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Preview, 1), 6, CatalogChannel.Preview, "Krea");
        return options;
    }

    [Fact]
    public async Task A_folder_behind_its_release_does_not_warn_about_what_the_update_brings_back()
    {
        // The issue: Preview's folder at v9 with Inpaint, Stable's folder still at v8 without it, Stable released v9
        // with the same content as Preview. The question said "Stable is at v8. Switching removes Inpaint".
        _saved.CatalogChannel = "Preview";
        var options = Shared(CatalogChannel.Preview);
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Preview, 1), 9, CatalogChannel.Preview, "Krea", "Inpaint");
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 8, CatalogChannel.Stable, "Krea");
        _service.NextPreview = channel => Release(channel, 9);
        _service.NextCheck = () => CatalogChecks.Available(9, CatalogChannel.Stable, [CatalogChecks.WorkloadAdded("Inpaint", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Stable);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        coordinator.PendingSwitch.Should().BeNull("the update offered after the switch brings Inpaint back");
        _service.PreviewedSwitches.Should().Equal((CatalogChannel.Preview, CatalogChannel.Stable));
        VerifySaved("Stable");
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        _service.ApplyCalls.Should().Be(0, "the switch itself still downloads nothing (#56)");
        coordinator.Installed!.HighestCatalogVersion.Should().Be(8);
        coordinator.UpdateAvailable.Should().BeTrue("v9 is offered as for any update");
    }

    [Fact]
    public async Task The_warning_names_what_the_newest_release_lacks_too()
    {
        var options = PreviewFolderLacksWan();
        _service.NextPreview = channel => Release(channel, 8, new WorkloadChange(IdOf("Wan"), "Wan", ChangeKind.Removed, "V1.0", null));
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch.Should().NotBeNull();
        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.PendingSwitch.Warning.Version.Should().Be(8, "the channel's newest release, which the question is about");
        _service.ApplyCalls.Should().Be(0);
        VerifyNothingSaved();

        await coordinator.ConfirmSwitchAsync();
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        _service.ApplyCalls.Should().Be(0);
        VerifySaved("Preview");
        coordinator.Installed!.HighestCatalogVersion.Should().Be(6, "the switch lands on what the folder holds");
    }

    [Fact]
    public async Task An_entry_the_release_brings_back_changed_counts_as_a_change_not_a_removal()
    {
        var options = PreviewFolderLacksWan();
        _service.NextPreview = channel => Release(channel, 8, new WorkloadChange(IdOf("Wan"), "Wan", ChangeKind.Updated, "V1.0", "V1.1"));
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch.Should().NotBeNull();
        coordinator.PendingSwitch!.Warning!.Removed.Should().BeEmpty();
        coordinator.PendingSwitch.Warning.ChangesText.Should().Be("changes 1 workload");
        coordinator.PendingSwitch.Preview.Workloads.Should().ContainSingle().Which.ToVersion.Should().Be("V1.1", "the list below the warning shows the same change");
    }

    [Fact]
    public async Task A_changed_entry_the_release_has_as_the_user_has_it_does_not_warn()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 7, CatalogChannel.Stable, "Krea");
        var previewFolder = options.WriteFolderFor(CatalogChannel.Preview, 1);
        WriteCatalog(previewFolder, 6, CatalogChannel.Preview, "Krea");
        // Preview's folder holds an older Krea; its release has the one the user has now.
        var krea = Path.Combine(previewFolder, CatalogSchema.WorkloadsDirectory, "Krea", CatalogSchema.WorkloadFileName);
        File.WriteAllText(krea, File.ReadAllText(krea).Replace("\"isReleaseConfig\": true", "\"isReleaseConfig\": true, \"description\": \"older\""));
        _service.NextPreview = channel => Release(channel, 7);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        coordinator.PendingSwitch.Should().BeNull();
        _service.PreviewedSwitches.Should().ContainSingle("the folders differed, so the release was asked");
        VerifySaved("Preview");
    }

    [Fact]
    public async Task Offline_the_warning_compares_the_two_folders()
    {
        var options = PreviewFolderLacksWan();
        _service.NextPreview = _ => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "No such host is known.");
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch.Should().NotBeNull();
        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.PendingSwitch.Warning.Version.Should().Be(6, "the version the switch lands on");
        VerifyNothingSaved();
    }

    [Fact]
    public async Task A_release_check_that_throws_leaves_the_folder_comparison()
    {
        var options = PreviewFolderLacksWan();
        _service.NextPreview = _ => throw new InvalidOperationException("broken");
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.PendingSwitch.Warning.Version.Should().Be(6);
    }

    [Fact]
    public async Task A_release_this_installer_cannot_read_brings_nothing_back()
    {
        // The update that would bring Wan back cannot be applied, so the loss is real.
        var options = PreviewFolderLacksWan();
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.RequiresNewerSoftware) with { Channel = channel, Remote = CatalogChecks.Remote(8, channel) };
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.PendingSwitch.Warning.Version.Should().Be(6);
    }

    [Fact]
    public async Task A_manifest_older_than_the_folder_brings_nothing_back()
    {
        // A cached copy of the manifest from before Preview dropped Wan: the check after the switch will not
        // offer it (the SDK's older-publication guard), so it cannot be what the user ends up with.
        var options = PreviewFolderLacksWan();
        var previewFolder = options.WriteFolderFor(CatalogChannel.Preview, 1);
        var newer = CatalogChecks.Remote(5, CatalogChannel.Preview).GeneratedAt.AddDays(1);
        new LocalCatalogState
        {
            Workloads = new SectionState(6, "abc", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Preview, GeneratedAt = newer },
            Workflows = new SectionState(6, "abc", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Preview, GeneratedAt = newer },
        }.Save(previewFolder);
        _service.NextPreview = channel => Release(channel, 5);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.PendingSwitch.Warning.Version.Should().Be(6);
    }

    /// <summary>Preview's folder state with a pack time per section, relative to the manifest <see cref="Release"/> answers with.</summary>
    private static void SavePreviewState(string folder, TimeSpan workloadsAfterManifest, TimeSpan workflowsAfterManifest)
    {
        var manifest = CatalogChecks.Remote(1, CatalogChannel.Preview).GeneratedAt;
        new LocalCatalogState
        {
            Workloads = new SectionState(6, "abc", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Preview, GeneratedAt = manifest + workloadsAfterManifest },
            Workflows = new SectionState(6, "abc", DateTimeOffset.UtcNow) { Channel = CatalogChannel.Preview, GeneratedAt = manifest + workflowsAfterManifest },
        }.Save(folder);
    }

    // Review round 1: the SDK decides "older publication" per section, and so does the check after the switch.
    [Fact]
    public async Task A_manifest_older_than_the_workflows_only_still_brings_a_workload_back()
    {
        // Preview's workflows came from a later publication (a workflows-only apply) than the manifest, its
        // workloads from an earlier one: the check after the switch offers Wan, so it is not lost.
        var options = PreviewFolderLacksWan();
        SavePreviewState(options.WriteFolderFor(CatalogChannel.Preview, 1), workloadsAfterManifest: TimeSpan.FromDays(-1), workflowsAfterManifest: TimeSpan.FromDays(1));
        _service.NextPreview = channel => Release(channel, 7);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull();
        VerifySaved("Preview");
    }

    [Fact]
    public async Task A_manifest_older_than_the_workloads_leaves_them_to_the_folders()
    {
        var options = PreviewFolderLacksWan();
        SavePreviewState(options.WriteFolderFor(CatalogChannel.Preview, 1), workloadsAfterManifest: TimeSpan.FromDays(1), workflowsAfterManifest: TimeSpan.FromDays(-1));
        _service.NextPreview = channel => Release(channel, 5);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.PendingSwitch.Warning.Version.Should().Be(6, "a manifest that is older for one section is not the release to name");
    }

    /// <summary>A release whose manifest is hashed under a recipe this SDK does not compute: the SDK compares versions alone.</summary>
    private static CatalogUpdateCheck UnderAnotherHashRecipe(CatalogUpdateCheck release)
    {
        release.Remote!.HashVersion = CatalogManifestBuilder.CurrentHashVersion + 1;
        return release;
    }

    // Review rounds 1 and 2: under another hash recipe the SDK compares versions alone, in the check after the
    // switch too. Which items the release has it still tells; a change of content under one version it does not.
    [Fact]
    public async Task Under_another_hash_recipe_a_missing_entry_the_release_has_still_comes_back()
    {
        var options = PreviewFolderLacksWan();
        _service.NextPreview = channel => UnderAnotherHashRecipe(Release(channel, 8));
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull("the check after the switch offers Wan as added, whatever the recipe");
        VerifySaved("Preview");
    }

    [Fact]
    public async Task Under_another_hash_recipe_a_change_of_content_stays_the_folders_answer()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 7, CatalogChannel.Stable, "Krea");
        var previewFolder = options.WriteFolderFor(CatalogChannel.Preview, 1);
        WriteCatalog(previewFolder, 6, CatalogChannel.Preview, "Krea");
        // Preview's folder holds another Krea under the same version: by versions alone nobody can tell whether
        // the release has the user's, and the check after the switch would not offer it.
        var krea = Path.Combine(previewFolder, CatalogSchema.WorkloadsDirectory, "Krea", CatalogSchema.WorkloadFileName);
        File.WriteAllText(krea, File.ReadAllText(krea).Replace("\"isReleaseConfig\": true", "\"isReleaseConfig\": true, \"description\": \"other\""));
        _service.NextPreview = channel => UnderAnotherHashRecipe(Release(channel, 7));
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Warning!.ChangesText.Should().Be("changes 1 workload");
        var row = coordinator.PendingSwitch.Preview.Workloads.Should().ContainSingle().Which;
        row.Kind.Should().Be(ChangeKind.Updated);
        row.FromVersion.Should().Be(row.ToVersion, "the folders' own entry: one version, other content");
        coordinator.PendingSwitch.Warning.Version.Should().Be(7, "the release was compared, and by its versions it keeps this change");
    }

    // Review round 3: where the folders hold two versions, the check after the switch sees it by versions alone too.
    [Fact]
    public async Task Under_another_hash_recipe_an_older_version_in_the_folder_comes_back_with_the_release()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 7, CatalogChannel.Stable, "Krea");
        var previewFolder = options.WriteFolderFor(CatalogChannel.Preview, 1);
        WriteCatalog(previewFolder, 6, CatalogChannel.Preview, "Krea");
        // Preview's folder holds Krea in another version than the user's; its release has the user's version,
        // so the release comparison names nothing and the check after the switch offers it.
        var krea = Path.Combine(previewFolder, CatalogSchema.WorkloadsDirectory, "Krea", CatalogSchema.WorkloadFileName);
        File.WriteAllText(krea, File.ReadAllText(krea).Replace("\"version\": 1", "\"version\": 2"));
        _service.NextPreview = channel => UnderAnotherHashRecipe(Release(channel, 7));
        // What the SDK answers for Preview's folder against that release, by versions alone.
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Preview, [new WorkloadChange(IdOf("Krea"), "Krea", ChangeKind.Updated, "V2.0", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        coordinator.PendingSwitch.Should().BeNull();
        _service.PreviewedSwitches.Should().ContainSingle("the folders differed, so the release was asked");
        VerifySaved("Preview");
        coordinator.UpdateAvailable.Should().BeTrue("the release that has the user's Krea is offered as for any update");
    }

    // Review round 2: the section still held against the release shows its entry as the release has it, and
    // the question names the folder's version, because the manifest is not the release for the other section.
    [Fact]
    public async Task With_the_workflows_older_a_workload_the_release_changes_is_shown_as_the_release_has_it()
    {
        var options = PreviewFolderLacksWan();
        SavePreviewState(options.WriteFolderFor(CatalogChannel.Preview, 1), workloadsAfterManifest: TimeSpan.FromDays(-1), workflowsAfterManifest: TimeSpan.FromDays(1));
        _service.NextPreview = channel => Release(channel, 7, new WorkloadChange(IdOf("Wan"), "Wan", ChangeKind.Updated, "V1.0", "V1.1"));
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Preview.Workloads.Should().ContainSingle().Which.ToVersion.Should().Be("V1.1");
        coordinator.PendingSwitch.Warning!.ChangesText.Should().Be("changes 1 workload");
        coordinator.PendingSwitch.Warning.Version.Should().Be(6);
    }

    // Review round 2: only a comparison that would ask is worth a request, not any difference between the folders.
    [Fact]
    public async Task Folders_that_differ_only_by_what_the_target_adds_ask_the_release_nothing()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 6, CatalogChannel.Stable, "Krea");
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Preview, 1), 7, CatalogChannel.Preview, "Krea", "Wan");
        _service.NextPreview = _ => throw new InvalidOperationException("no request expected");
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull();
        _service.PreviewedSwitches.Should().BeEmpty();
        VerifySaved("Preview");
    }

    [Fact]
    public async Task Of_the_entries_the_folder_lacks_only_those_the_release_lacks_too_are_named()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 7, CatalogChannel.Stable, "Krea", "Wan", "Flux");
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Preview, 1), 6, CatalogChannel.Preview, "Krea", "New");
        // Preview's release has Flux again, and still no Wan.
        _service.NextPreview = channel => Release(channel, 8, new WorkloadChange(IdOf("Wan"), "Wan", ChangeKind.Removed, "V1.0", null));
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.PendingSwitch.Preview.Workloads.Select(w => (w.Name, w.Kind)).Should().BeEquivalentTo(
            [("New", ChangeKind.Added), ("Wan", ChangeKind.Removed)], "what the folder adds stays in the list, what the release brings back goes");
    }

    private static void WriteWorkflow(string folder, string name, string ownerWorkload)
    {
        var item = Path.Combine(folder, CatalogSchema.WorkflowsDirectory, name);
        Directory.CreateDirectory(item);
        File.WriteAllText(Path.Combine(item, CatalogSchema.WorkflowMetaFileName),
            $$"""{ "id": "{{IdOf(name)}}", "name": "{{name}}", "version": 1, "workloads": ["{{IdOf(ownerWorkload)}}"] }""");
        File.WriteAllText(Path.Combine(item, CatalogSchema.WorkflowFileName), "{}");
    }

    [Fact]
    public async Task Workflows_follow_the_same_rule()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        var stableFolder = options.WriteFolderFor(CatalogChannel.Stable, 1);
        WriteCatalog(stableFolder, 7, CatalogChannel.Stable, "Krea");
        WriteWorkflow(stableFolder, "Upscale", "Krea");
        WriteWorkflow(stableFolder, "Inpaint", "Krea");
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Preview, 1), 6, CatalogChannel.Preview, "Krea");
        // Preview's release has Inpaint again, and still no Upscale.
        _service.NextPreview = channel => Release(channel, 8) with
        {
            Outcome = CatalogUpdateOutcome.UpdatesAvailable,
            Workflows = [new WorkflowChange(IdOf("Upscale"), "Upscale", ["Krea"], ChangeKind.Removed, "V1.0", null)],
        };
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Preview.Workflows.Select(w => (w.Name, w.Kind)).Should().Equal(("Upscale", ChangeKind.Removed));
        coordinator.PendingSwitch.Warning!.Removed.Should().ContainSingle().Which.Should().Contain("Upscale");
    }

    // Review round 1: a release entry counts as the release comparison flags it, not as the folders' index does.
    [Fact]
    public async Task A_change_the_release_makes_for_another_app_only_is_not_asked_about()
    {
        var options = PreviewFolderLacksWan();
        _service.NextPreview = channel =>
            Release(channel, 8, new WorkloadChange(IdOf("Wan"), "Wan", ChangeKind.Updated, "V1.0", "V1.1")).Targeting(WorkloadTargetType.DiffusionNexusCore);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull();
        VerifySaved("Preview");
    }

    // Review round 1: the app shares the folder being left and can change it between the two comparisons.
    [Fact]
    public async Task A_release_comparison_that_contradicts_the_folders_leaves_their_answer()
    {
        var options = PreviewFolderLacksWan();
        _service.NextPreview = channel => Release(channel, 8, new WorkloadChange(IdOf("Wan"), "Wan", ChangeKind.Added, null, "V1.0"));
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.PendingSwitch.Preview.Workloads.Should().ContainSingle().Which.Kind.Should().Be(ChangeKind.Removed);
    }

    [Fact]
    public async Task While_the_release_is_asked_the_page_says_checking_and_nothing_else_starts()
    {
        var options = PreviewFolderLacksWan();
        var hold = new TaskCompletionSource();
        _service.HoldCheck = hold;
        _service.NextPreview = channel => Release(channel, 8, new WorkloadChange(IdOf("Wan"), "Wan", ChangeKind.Removed, "V1.0", null));
        using var coordinator = Create(options);

        var switching = coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        SpinWait.SpinUntil(() => _service.PreviewedSwitches.Count == 1, 10_000).Should().BeTrue();

        coordinator.Phase.Should().Be(CatalogUpdatePhase.Checking);
        coordinator.PendingSwitch.Should().BeNull();
        (await coordinator.SetAutoApplyAsync(true)).Should().BeFalse("refused like during any switch");
        // Not awaited outright: a second switch that got through would wait on the hold, and the test with it.
        var second = coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        (await Task.WhenAny(second, Task.Delay(5000))).Should().BeSameAs(second, "a second switch is refused at once while the first one asks");
        _service.PreviewedSwitches.Should().ContainSingle();
        VerifyNothingSaved();

        hold.SetResult();
        await switching;

        coordinator.PendingSwitch!.Warning!.Removed.Should().Equal("Wan");
        coordinator.Phase.Should().NotBe(CatalogUpdatePhase.Checking);
    }

    [Fact]
    public async Task A_release_that_would_remove_something_does_not_warn_about_a_folder_that_keeps_it()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 6, CatalogChannel.Stable, "Krea", "Wan");
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Preview, 1), 6, CatalogChannel.Preview, "Krea", "Wan");
        _service.NextPreview = _ => StableRemoves("Wan");
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();

        coordinator.PendingSwitch.Should().BeNull();
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        _service.PreviewedSwitches.Should().BeEmpty("folders with the same content take nothing away, so there is nothing to ask the release");
    }

    // ----- #56: a channel with no catalog on this PC asks before it downloads -----

    /// <summary>The installer follows Stable, whose folder is at v6. Preview has no folder and its release is v7.</summary>
    private CatalogOptions NoFolderForPreview()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        State(6, CatalogChannel.Stable).Save(options.WriteFolderFor(CatalogChannel.Stable, 1));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel, Remote = CatalogChecks.Remote(7, channel) };
        return options;
    }

    [Fact]
    public async Task A_channel_with_no_folder_asks_before_it_downloads()
    {
        var options = NoFolderForPreview();
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch.Should().NotBeNull();
        coordinator.PendingSwitch!.Target.Should().Be(CatalogChannel.Preview);
        coordinator.PendingSwitch.Downloads.Should().BeTrue();
        coordinator.PendingSwitch.Warning.Should().BeNull("it takes nothing away");
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        _service.ApplyCalls.Should().Be(0);
        VerifyNothingSaved();
        coordinator.ContentGeneration.Should().Be(0, "the app still reads the same folder");
    }

    [Fact]
    public async Task Switch_downloads_the_release_the_question_named()
    {
        var options = NoFolderForPreview();
        using var coordinator = Create(options);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        VerifySaved("Preview");
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
        _service.ApplyCalls.Should().Be(1);
        _service.AppliedCheck!.IsSwitchPreview.Should().BeTrue();
        _service.AppliedCheck.Remote!.CatalogVersion.Should().Be(7);
    }

    [Fact]
    public async Task Keep_downloads_nothing_and_stays_on_the_channel()
    {
        var options = NoFolderForPreview();
        using var coordinator = Create(options);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.KeepChannel();

        coordinator.PendingSwitch.Should().BeNull();
        coordinator.Channel.Should().Be(CatalogChannel.Stable);
        _service.ApplyCalls.Should().Be(0);
        VerifyNothingSaved();
    }

    [Fact]
    public async Task A_release_that_only_adds_still_asks_when_the_channel_has_no_folder()
    {
        var options = NoFolderForPreview();
        _service.NextPreview = _ => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Downloads.Should().BeTrue();
        coordinator.PendingSwitch.Warning.Should().BeNull();
        _service.ApplyCalls.Should().Be(0);
    }

    [Fact]
    public async Task A_release_that_removes_something_says_both()
    {
        var options = NoFolderForPreview();
        _service.NextPreview = _ => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadRemoved("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Downloads.Should().BeTrue();
        coordinator.PendingSwitch.Warning!.Removed.Should().Equal("Wan-2.3");
    }

    [Fact]
    public async Task Automatic_updates_do_not_answer_the_question()
    {
        // The setting is about updates the startup check finds, not a catalog the user never had.
        var options = NoFolderForPreview();
        _saved.ApplyCatalogUpdatesAutomatically = true;
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Downloads.Should().BeTrue();
        _service.ApplyCalls.Should().Be(0);
    }

    [Fact]
    public async Task Offline_there_is_nothing_to_download_so_nothing_is_asked()
    {
        var options = NoFolderForPreview();
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.Failed, "No such host is known.") with { Channel = channel };
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull();
        VerifySaved("Preview");
        _service.ApplyCalls.Should().Be(0);
    }

    // Review round 1: both folders exist and Preview's state file is locked for a moment, by the other
    // app or a scan. Read as "no folder", the switch asked to download and then moved its version.
    [Fact]
    public async Task A_locked_state_file_is_not_a_channel_with_no_folder()
    {
        var options = BothFoldersOnPreview();
        options.Channel = CatalogChannel.Stable;
        _saved.CatalogChannel = "Stable";
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = CatalogChannel.Preview };
        using var coordinator = Create(options);
        var state = Path.Combine(options.ReadFolderFor(CatalogChannel.Preview), CatalogSchema.StateFileName);

        using (File.Open(state, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
            Settle(coordinator);
        }

        coordinator.PendingSwitch.Should().BeNull();
        VerifySaved("Preview");
        _service.ApplyCalls.Should().Be(0, "a switch never applies to a channel that has a folder");
    }

    // Review round 1: data the comparison cannot digest ended the switch with "could not be saved",
    // for as long as that data was there. The release preview turns the same throw into a failed check.
    [Fact]
    public async Task Folders_that_cannot_be_compared_do_not_stop_the_switch()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        var stableFolder = options.WriteFolderFor(CatalogChannel.Stable, 1);
        WriteCatalog(stableFolder, 6, CatalogChannel.Stable, "Krea", "Wan");
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Preview, 1), 7, CatalogChannel.Preview, "Krea");
        // A second workload with the id of the first, in the folder being left: the comparison indexes that side by id.
        File.WriteAllText(Path.Combine(stableFolder, CatalogSchema.WorkloadsDirectory, "Wan", CatalogSchema.WorkloadFileName),
            File.ReadAllText(Path.Combine(stableFolder, CatalogSchema.WorkloadsDirectory, "Krea", CatalogSchema.WorkloadFileName)));
        _service.NextPreview = channel => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel };
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        VerifySaved("Preview");
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
    }

    // Review round 1: the automatic apply after a switch is for a folder that was followed. Here the
    // install hid the question, so the setting must not answer it when the install ends mid-check.
    [Fact]
    public async Task A_switch_held_by_an_install_never_downloads_by_itself_afterwards()
    {
        var options = NoFolderForPreview();
        _saved.ApplyCatalogUpdatesAutomatically = true;
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        var hold = new TaskCompletionSource();
        _service.NextPreview = channel =>
        {
            _service.HoldCheck = hold;   // the preview itself is not held; the check after it is
            return CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = channel, Remote = CatalogChecks.Remote(7, channel) };
        };
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Idle);
        hold.SetResult();
        SpinWait.SpinUntil(() => coordinator.Phase == CatalogUpdatePhase.Checked, 10_000).Should().BeTrue();
        await Task.Delay(300);

        _service.ApplyCalls.Should().Be(0);
        coordinator.CanApply.Should().BeTrue("the release waits for a click");
    }

    // Review round 2: the warning waits, the install ends, and Switch starts a download. The question
    // the user answered has to have said so.
    [Fact]
    public async Task A_warning_raised_during_an_install_still_says_what_Switch_will_download()
    {
        var options = NoFolderForPreview();
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _service.NextPreview = _ => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadRemoved("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        coordinator.PendingSwitch!.Warning.Should().NotBeNull();
        coordinator.PendingSwitch.Downloads.Should().BeTrue();
    }

    // Review round 3: nothing was asked because an install ran, and it ended during the save.
    [Fact]
    public async Task An_install_ending_during_the_save_does_not_start_a_download_nobody_was_asked_about()
    {
        var options = NoFolderForPreview();
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync((UserSettings s, CancellationToken _) =>
                 {
                     _session.SetupGet(x => x.Phase).Returns(InstallPhase.Idle);
                     return s;
                 });
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull();
        _service.ApplyCalls.Should().Be(0);
        coordinator.CanApply.Should().BeTrue("the release waits for a click");
    }

    // Review round 4: the question said the download comes after the install, and Switch was answered
    // while that was still true. The install ending during the save must not bring the download forward.
    [Fact]
    public async Task An_install_ending_during_the_save_keeps_the_download_the_question_put_off()
    {
        var options = NoFolderForPreview();
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _service.NextPreview = _ => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadRemoved("Wan-2.3", "V1.0")]);
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync((UserSettings s, CancellationToken _) =>
                 {
                     _session.SetupGet(x => x.Phase).Returns(InstallPhase.Idle);
                     return s;
                 });
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        coordinator.PendingSwitch!.Downloads.Should().BeTrue();

        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(0);
        coordinator.CanApply.Should().BeTrue("the release waits for a click");
    }

    // Review round 5: the question says what Switch does now, so the answer goes by the install then.
    [Fact]
    public async Task An_install_ending_while_the_question_waits_leaves_Switch_to_download()
    {
        var options = NoFolderForPreview();
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _service.NextPreview = _ => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadRemoved("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Idle);
        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(1);
    }

    [Fact]
    public async Task An_install_starting_while_the_question_waits_holds_the_download()
    {
        var options = NoFolderForPreview();
        using var coordinator = Create(options);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        coordinator.PendingSwitch!.Downloads.Should().BeTrue();

        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(0);
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
    }

    [Fact]
    public async Task An_install_starting_during_the_save_holds_the_download()
    {
        var options = NoFolderForPreview();
        _settings.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
                 .ReturnsAsync((UserSettings s, CancellationToken _) =>
                 {
                     _session.SetupGet(x => x.Phase).Returns(InstallPhase.Running);
                     return s;
                 });
        using var coordinator = Create(options);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);

        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(0);
        coordinator.Channel.Should().Be(CatalogChannel.Preview);
    }

    [Fact]
    public async Task Another_app_filling_the_folder_while_the_question_waits_is_followed_not_downloaded()
    {
        var options = NoFolderForPreview();
        using var coordinator = Create(options);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        coordinator.PendingSwitch!.Downloads.Should().BeTrue();

        State(7, CatalogChannel.Preview).Save(options.WriteFolderFor(CatalogChannel.Preview, 1));
        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(0);
        coordinator.Installed!.HighestCatalogVersion.Should().Be(7);
    }

    // Review round 3: the warning compared two folders, so its preview has nothing to download, and the
    // target's state went while it waited. Applying it failed with "Nothing to apply", again on each retry.
    [Fact]
    public async Task A_folder_that_goes_while_a_warning_waits_does_not_apply_the_comparison()
    {
        _saved.CatalogChannel = "Stable";
        var options = Shared();
        WriteCatalog(options.WriteFolderFor(CatalogChannel.Stable, 1), 7, CatalogChannel.Stable, "Krea", "Wan");
        var previewFolder = options.WriteFolderFor(CatalogChannel.Preview, 1);
        WriteCatalog(previewFolder, 6, CatalogChannel.Preview, "Krea");
        // Preview's release lacks Wan as its folder does, so the warning waits (#86).
        _service.NextPreview = channel => Release(channel, 7, new WorkloadChange(IdOf("Wan"), "Wan", ChangeKind.Removed, "V1.0", null));
        _service.NextCheck = () => CatalogChecks.Available(7, CatalogChannel.Preview, [CatalogChecks.WorkloadAdded("Wan-2.3", "V1.0")]);
        using var coordinator = Create(options);
        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        coordinator.PendingSwitch!.Downloads.Should().BeFalse();

        File.Delete(Path.Combine(previewFolder, CatalogSchema.StateFileName));
        await coordinator.ConfirmSwitchAsync();
        Settle(coordinator);

        _service.ApplyCalls.Should().Be(0);
        coordinator.LastApplyFailed.Should().BeFalse();
        coordinator.CanApply.Should().BeTrue("the check of the folder offers the real release");
    }

    [Fact]
    public async Task During_an_install_nothing_downloads_so_nothing_is_asked()
    {
        var options = NoFolderForPreview();
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        _service.NextCheck = () => CatalogChecks.Outcome(CatalogUpdateOutcome.UpToDate) with { Channel = CatalogChannel.Preview };
        using var coordinator = Create(options);

        await coordinator.SwitchChannelAsync(CatalogChannel.Preview);
        Settle(coordinator);

        coordinator.PendingSwitch.Should().BeNull();
        VerifySaved("Preview");
        _service.ApplyCalls.Should().Be(0);
    }
}

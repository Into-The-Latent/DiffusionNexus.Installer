using Bunit;
using DiffusionNexus.Installer.Core.Catalog;
using DiffusionNexus.Installer.Core.Content;
using DiffusionNexus.Installer.Core.Gallery;
using DiffusionNexus.Installer.Core.Host;
using DiffusionNexus.Installer.Core.Install;
using DiffusionNexus.Installer.Core.Modules;
using DiffusionNexus.Installer.Core.Updates;
using DiffusionNexus.Installer.Core.Wizard;
using DiffusionNexus.Installer.Electron.Components.Wizard;
using DiffusionNexus.Installer.Electron.Services;
using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.Entities;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services;
using DiffusionNexus.Installer.SDK.Services.Hardware;
using DiffusionNexus.Installer.SDK.Shared.Services.Feedback;
using DiffusionNexus.Installer.SDK.Services.Settings;
using DiffusionNexus.Installer.SDK.Shared;
using DiffusionNexus.Installer.Tests.Support;
using FluentAssertions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Moq;
using Xunit;
// Aliased: the page type is called Install and so is DiffusionNexus.Installer.Core.Install,
// which this file needs for InstallPhase.
using InstallPage = DiffusionNexus.Installer.Electron.Components.Pages.Install;

namespace DiffusionNexus.Installer.Tests.Components;

/// <summary>
/// Renders the real Install page. The whole-branch review found the wizard could not complete a
/// single install — panel edits never re-rendered the parent, so Next stayed disabled — and the fix
/// was five lines of wiring no test covered: deleting any of them would restore the bug with the
/// suite still green. These render the page and drive it the way a user does.
/// </summary>
public class InstallPageTests : BunitContext
{
    private static readonly Guid WorkloadId = Guid.NewGuid();

    private readonly FakeCatalogProvenance _provenance = new(() => "Catalog v6 (Preview, 2df647e)");
    private IPreInstallationService _preInstallation = new PreInstallationService();
    private TimeSpan _folderAnswerWait = TimeSpan.FromSeconds(30);
    private Mock<IUserSettingsRepository>? _registeredSettings;

    private static InstallationConfiguration Workload(string name = "Fooocus")
    {
        var w = new InstallationConfiguration { Id = WorkloadId, Name = name };
        w.Repository.Type = RepositoryType.Fooocus;
        return w;
    }

    /// <summary>
    /// Registers the page's dependencies. Takes the whole catalog rather than just the workload
    /// under test: the page counts how many workloads the chosen software offers, so a test about
    /// the multi-workload case needs a way to say there are more.
    /// </summary>
    private Mock<IInstallSession> Register(params InstallationConfiguration[] workloads)
    {
        var settings = _registeredSettings = new Mock<IUserSettingsRepository>();
        settings.Setup(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserSettings());

        var source = new Mock<IWorkloadSource>();
        source.Setup(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(workloads);
        source.Setup(s => s.GetLamaCppWheelsAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var session = new Mock<IInstallSession>();
        session.SetupGet(s => s.Phase).Returns(InstallPhase.Idle);
        session.SetupGet(s => s.LogLines).Returns([]);
        session.Setup(s => s.Tail(It.IsAny<int>())).Returns([]);
        session.SetupGet(s => s.ReportRows).Returns([]);

        Services.AddSingleton(source.Object);
        // The page asks the software's SoftwareEntry whether its tile came straight here.
        Services.AddSingleton<GalleryBuilder>();
        Services.AddSingleton(session.Object);

        var preflight = new Mock<IModelPreflight>();
        preflight.Setup(p => p.RunAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreflightResult(true, null));
        Services.AddSingleton(preflight.Object);

        Services.AddSingleton(Mock.Of<IUserPrompt>());
        Services.AddSingleton(new WorkloadPicks());
        Services.AddSingleton(Mock.Of<IFolderPicker>());
        Services.AddSingleton(Mock.Of<IPostInstallActions>());
        Services.AddSingleton(Mock.Of<IClipboard>());

        // The install stage hands its log box to a script; bUnit runs no JavaScript, so the module
        // is planned rather than executed.
        JSInterop.SetupModule("./js/install-log.js")
            .SetupModule("follow", _ => true)
            .SetupVoid("dispose", _ => true)
            .SetVoidResult();

        // The wizard now wears the same <ScreenShell> as the screens before it, and the shell
        // hosts <FeedbackDialog> -- which resolves this at construction even while closed.
        Services.AddSingleton(Mock.Of<IFeedbackReportingService>());
        Services.AddSingleton(OfflineCommunityLinks.Cache());
        Services.AddSingleton(OfflineServerMessages.Cache());
        UpdateSignals.Register(Services);
        Services.AddSingleton<ICatalogProvenance>(_provenance);
        Services.AddSingleton(new WizardModuleRegistry(() =>
        [
            new InstallFolderModule(settings.Object, _preInstallation) { AnswerWait = _folderAnswerWait },
            new ShortcutsModule(),
            new DisclaimerModule(),
        ]));

        return session;
    }

    [Fact]
    public void Next_waits_for_a_folder_being_checked_while_the_page_stays_usable()
    {
        // #60. With the check back on the render, Input would wait the gate out and come back
        // with Next already enabled, so the first assertion fails rather than the test hanging.
        using var gate = new ManualResetEventSlim();
        var check = new Mock<IPreInstallationService>();
        check.Setup(c => c.ValidateTargetFolder(It.IsAny<InstallationConfiguration>(), It.IsAny<string>(), It.IsAny<InstallationType>()))
            .Returns(() =>
            {
                gate.Wait(TimeSpan.FromSeconds(5));
                return PreInstallationValidationResult.Success(@"\\nas\share\AI\Fooocus", false, false);
            });
        _preInstallation = check.Object;
        _folderAnswerWait = TimeSpan.FromMilliseconds(10);
        Register(Workload());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.Find(".path-row input").Input(@"\\nas\share\AI");

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next")
            .HasAttribute("disabled").Should().BeTrue("the folder has no answer yet");
        page.Find(".folder-check").TextContent.Should().Contain("Checking this folder");

        gate.Set();

        page.WaitForAssertion(() =>
        {
            page.FindAll(".folder-check").Should().BeEmpty();
            page.FindAll("button").Single(b => b.TextContent.Trim() == "Next")
                .HasAttribute("disabled").Should().BeFalse("the answer reaches the page that owns Next");
        }, TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task A_click_on_Next_that_beat_the_folder_check_saves_nothing()
    {
        // The click left the browser while Next still looked enabled. Saving here would make a
        // folder nobody has an answer for the one every later wizard opens with.
        using var gate = new ManualResetEventSlim();
        var check = new Mock<IPreInstallationService>();
        check.Setup(c => c.ValidateTargetFolder(It.IsAny<InstallationConfiguration>(), It.IsAny<string>(), It.IsAny<InstallationType>()))
            .Returns((InstallationConfiguration _, string folder, InstallationType _) =>
            {
                if (folder.StartsWith(@"\\", StringComparison.Ordinal)) gate.Wait(TimeSpan.FromSeconds(30));
                return PreInstallationValidationResult.Success(folder, false, false);
            });
        _preInstallation = check.Object;
        _folderAnswerWait = TimeSpan.FromMilliseconds(100);
        Register(Workload());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.Find(".path-row input").Input(@"E:\AI");
        page.WaitForAssertion(() => page.FindAll("button").Single(b => b.TextContent.Trim() == "Next")
            .HasAttribute("disabled").Should().BeFalse(), TimeSpan.FromSeconds(30));
        var nextAsTheBrowserLastSawIt = page.FindAll("button").Single(b => b.TextContent.Trim() == "Next");

        page.Find(".path-row input").Input(@"\\nas\share\AI");
        await nextAsTheBrowserLastSawIt.ClickAsync(new MouseEventArgs());
        gate.Set();

        _registeredSettings!.Verify(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public void Typing_a_folder_re_enables_Next_on_the_page_that_owns_it()
    {
        // The Critical regression. The module's answer lives in a CHILD component; without the
        // page's Changed callback, this page never re-renders and Next stays disabled forever.
        Register(Workload());

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        var next = page.FindAll("button").Single(b => b.TextContent.Trim() == "Next");
        next.HasAttribute("disabled").Should().BeTrue("no install folder has been chosen yet");

        page.Find(".path-row input").Input(@"C:\Installs\Fooocus");

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next")
            .HasAttribute("disabled").Should().BeFalse("the folder is now set, so the stage validates");
    }

    [Fact]
    public void A_software_reached_straight_from_its_tile_opens_with_the_hero()
    {
        // Fooocus has one workload, so the welcome tile came straight here and nothing has yet
        // told the user what they actually picked.
        Register(Workload());

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll(".hero").Should().HaveCount(1);
        page.FindAll(".hero .workload-version").Should().BeEmpty("a lone workload came from the software tile");
        page.FindAll("h1").Should().HaveCount(1, "the hero names the workload; a second heading repeats it");
    }

    [Fact]
    public void A_workload_picked_from_a_workload_screen_opens_with_the_hero_too()
    {
        // The workload card has no room for the description -- it is a hover tooltip there -- so
        // this is the first place a ComfyUI user can read what the pack does. The version line is
        // how the hero says it knows it came from a workload screen.
        var sibling = new InstallationConfiguration { Id = Guid.NewGuid(), Name = "Fooocus Nightly" };
        sibling.Repository.Type = RepositoryType.Fooocus;
        Register(Workload(), sibling);

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll(".hero").Should().HaveCount(1);
        page.FindAll(".hero .workload-version").Should().HaveCount(1);
        page.FindAll("h1").Should().HaveCount(1, "the hero names the workload; a second heading repeats it");
    }

    [Fact]
    public void A_legacy_sibling_does_not_make_a_lone_workload_look_picked_from_a_workload_screen()
    {
        // The welcome tile counts only current workloads (SoftwareEntry.CurrentWorkloads), so one
        // current Fooocus pack beside a legacy one still comes straight here from the tile. The
        // hero has to answer the same question the tile did.
        var legacy = new InstallationConfiguration { Id = Guid.NewGuid(), Name = "Fooocus 1.x", IsLegacy = true };
        legacy.Repository.Type = RepositoryType.Fooocus;
        Register(Workload(), legacy);

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll(".hero").Should().HaveCount(1);
        page.FindAll(".hero .workload-version").Should().BeEmpty("the software tile came straight here");
    }

    [Fact]
    public void A_legacy_pack_beside_one_current_pack_still_looks_picked_from_the_workload_screen()
    {
        // The other half of the test above. Counting current workloads left the legacy pack out of
        // its own software's count, so a single current sibling made the legacy pack read as the
        // tile's lone workload: software logo, no version. No tile leads to a legacy pack; only the
        // workload screen's switch does.
        var legacy = Workload("Fooocus 1.x");
        legacy.IsLegacy = true;
        var current = new InstallationConfiguration { Id = Guid.NewGuid(), Name = "Fooocus" };
        current.Repository.Type = RepositoryType.Fooocus;
        Register(legacy, current);

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll(".hero .workload-version").Should().HaveCount(1, "the switch on the workload screen came here");
    }

    [Fact]
    public void The_hero_stays_up_past_the_first_stage()
    {
        // It began as a first-stage greeting. Kept through the question stages it is what makes
        // the wizard read as one screen about one workload instead of unrelated forms.
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.FindAll(".hero").Should().HaveCount(1);

        page.Find(".path-row input").Input(@"C:\Installs\Fooocus");
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();

        page.FindAll(".hero").Should().HaveCount(1);
        page.FindAll(".hero-compact").Should().BeEmpty("only Confirm uses the compact form");
        page.FindAll("h1").Should().HaveCount(1, "the hero names the workload; a second heading repeats it");
    }

    [Fact]
    public void Every_stage_offers_a_way_back_to_the_gallery()
    {
        // Without this an Electron user -- no address bar, no menu -- is trapped: Back is disabled
        // at stage 0, and a GPU-blocked stage validates false forever so Next never enables.
        Register(Workload());

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Cancel");

        page.Find(".wizard-actions button").Click();
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/");
    }

    /// <summary>A session whose most recent run, of the workload under test, ended in failure.</summary>
    private async Task<WizardPlan> RegisterFinishedRun()
    {
        var session = Register(Workload());
        var plan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = Workload() });

        session.SetupGet(s => s.Phase).Returns(InstallPhase.Failed);
        session.SetupGet(s => s.Plan).Returns(plan);
        return plan;
    }

    [Fact]
    public async Task Coming_back_from_a_side_trip_re_opens_the_finished_installs_report()
    {
        // Review finding on PR #24: the rejoin was gated on Running, so a user reading a FAILED
        // install's report who looked at Licences and pressed Back got a fresh "Install location"
        // for the workload that had just failed, the report gone as if the run never happened.
        var plan = await RegisterFinishedRun();
        var target = Services.GetRequiredService<ReturnTarget>();
        target.Remember($"install/{WorkloadId}");
        target.InstallOnScreen = plan;
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll(".install-split").Should().HaveCount(1, "the finished run's install stage, not a new wizard");
        page.FindAll(".path-row input").Should().BeEmpty();
        Mock.Get(Services.GetRequiredService<IInstallSession>())
            .Verify(s => s.StartAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()), Times.Never,
                "re-opening a report must never start an install");
    }

    // ----- #45: a wizard left mid-configuration -----

    private const string Folder = @"C:\Installs\Fooocus";

    /// <summary>Opens the wizard at its URL (so its shell records it as Back's target) and types a folder.</summary>
    private async Task<ReturnTarget> AnsweredAndLeftAsync()
    {
        Register(Workload());
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.Find(".path-row input").Input(Folder);

        // The side trip: the page goes away; /licenses and /updates wear no shell and record nothing.
        await DisposeComponentsAsync();
        return Services.GetRequiredService<ReturnTarget>();
    }

    private IRenderedComponent<InstallPage> ComeBack() => Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

    private static bool NextEnabled(IRenderedComponent<InstallPage> page) =>
        !page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").HasAttribute("disabled");

    [Fact]
    public async Task Coming_back_from_a_side_trip_keeps_the_answers_already_given()
    {
        // Issue #45: every return used to build a new WizardRun, so a look at Licences reset the
        // whole wizard -- no catalog change needed.
        await AnsweredAndLeftAsync();

        var page = ComeBack();

        page.Find(".path-row input").GetAttribute("value").Should().Be(Folder);
        NextEnabled(page).Should().BeTrue("the folder answer is still there, so the stage still validates");
    }

    [Fact]
    public async Task A_wizard_left_before_a_catalog_apply_starts_over()
    {
        // Built from the old catalog: Back leads home after an apply (#32), and a way back here
        // (a reconnect, a remembered link) must not revive it either.
        var target = await AnsweredAndLeftAsync();
        ((StubCatalogUpdateCoordinator)Services.GetRequiredService<ICatalogUpdateCoordinator>()).ContentGeneration++;

        var page = ComeBack();

        page.Find(".path-row input").GetAttribute("value").Should().BeNullOrEmpty();
        target.WizardInProgress.Should().NotBeNull("the new wizard is kept in its place")
            .And.Subject.As<KeptWizard>().ReadUnder.Should().Be(1);
    }

    [Fact]
    public async Task Picking_the_workload_again_from_the_gallery_starts_a_new_wizard()
    {
        var target = await AnsweredAndLeftAsync();
        target.Remember("software/Fooocus");

        var page = ComeBack();

        page.Find(".path-row input").GetAttribute("value").Should().BeNullOrEmpty();
    }

    [Fact]
    public void Cancel_forgets_the_wizard()
    {
        Register(Workload());
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        var target = Services.GetRequiredService<ReturnTarget>();
        target.WizardInProgress.Should().NotBeNull();

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Cancel").Click();

        target.WizardInProgress.Should().BeNull();
    }

    [Fact]
    public async Task Picking_the_same_workload_again_starts_a_new_wizard_not_the_old_report()
    {
        // The other half of that fix. The finished run is still the session's most recent plan,
        // but the user arrived from the workload screen, not back to where they were -- they
        // asked to install it again.
        var plan = await RegisterFinishedRun();
        var target = Services.GetRequiredService<ReturnTarget>();
        target.Remember("software/Fooocus");
        target.InstallOnScreen = plan;
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll(".install-split").Should().BeEmpty();
        page.FindAll(".path-row input").Should().HaveCount(1, "a fresh wizard opens on the install folder");
    }

    [Fact]
    public async Task A_finished_run_the_user_already_left_is_not_re_opened_by_a_side_trip_from_a_new_wizard()
    {
        // Done was pressed (which forgets the run), the same workload was picked again, and the
        // side trip happened from the NEW wizard's first stage. Same URL, so only the forgotten
        // run tells this apart from the first case.
        await RegisterFinishedRun();
        var target = Services.GetRequiredService<ReturnTarget>();
        target.Remember($"install/{WorkloadId}");
        target.InstallOnScreen = null;
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll(".install-split").Should().BeEmpty();
        page.FindAll(".path-row input").Should().HaveCount(1);
    }

    [Fact]
    public async Task Show_the_running_install_brings_it_up_even_on_the_same_kind_of_page()
    {
        // /install/{B} to /install/{A} reuses this page, so its first-render setup doesn't run again.
        var other = new InstallationConfiguration { Id = Guid.NewGuid(), Name = "Workload A" };
        other.Repository.Type = RepositoryType.Fooocus;

        var session = Register(Workload("Workload B"));
        var runningPlan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = other });

        session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        session.SetupGet(s => s.Plan).Returns(runningPlan);

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.FindAll("button").Single(b => b.TextContent == "Show the running install").Click();

        page.Markup.Should().NotContain("Another installation is running");
        page.Markup.Should().Contain("Installing");
    }

    [Fact]
    public async Task An_install_of_another_workload_refuses_rather_than_reporting_its_progress()
    {
        // Previously this page built a whole wizard for workload B, walked the user to the Install
        // stage, silently started nothing, and then rendered workload A's progress, log and
        // "Installation complete" banner under B's name.
        var other = new InstallationConfiguration { Id = Guid.NewGuid(), Name = "Workload A" };
        other.Repository.Type = RepositoryType.Fooocus;

        var session = Register(Workload("Workload B"));
        var runningPlan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = other });

        session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        session.SetupGet(s => s.Plan).Returns(runningPlan);

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.Markup.Should().Contain("Another installation is running");
        page.Markup.Should().Contain("Workload A", "the user must be told which install is blocking");
        page.Markup.Should().NotContain("Installing", "workload B's install screen must not be shown");
    }

    [Fact]
    public async Task A_reconnect_to_the_running_workload_rejoins_its_install()
    {
        var workload = Workload();
        var session = Register(workload);

        var runningPlan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = workload });

        session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        session.SetupGet(s => s.Plan).Returns(runningPlan);

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.Markup.Should().Contain("Installing");
        page.Markup.Should().NotContain("Another installation is running");
        session.Verify(s => s.StartAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()), Times.Never,
            "the run is already under way; a reconnect must not start a second one");
    }

    [Fact]
    public async Task A_finished_install_offers_the_gallery_back_and_a_running_one_offers_Cancel()
    {
        // The exit from a finished install. It must NOT appear while the run is still going, and
        // the Cancel button must -- which is why it lives in InstallStage, the component that
        // subscribes to Session.Changed, rather than on the page, which never re-renders.
        var workload = Workload();
        var session = Register(workload);

        var runningPlan = await new WizardModuleRegistry(() => [])
            .BuildPlanAsync(new WizardSelection { Workload = workload });

        session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        session.SetupGet(s => s.Plan).Returns(runningPlan);

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Cancel installation");
        page.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == "Back to all software");

        session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
        session.Raise(s => s.Changed += null);

        page.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Back to all software");
        page.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == "Cancel installation");

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Back to all software").Click();
        Services.GetRequiredService<NavigationManager>().Uri.Should().EndWith("/");
    }

    [Fact]
    public void The_disclaimer_gates_the_confirm_stage()
    {
        // Confirm has no modules but the disclaimer, so without it ValidationErrors is empty there
        // and Next starts an irreversible install with nothing accepted.
        Register(Workload());

        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.Find(".path-row input").Input(@"C:\Installs\Fooocus");

        // Location -> System -> Confirm.
        while (!page.Markup.Contains("Ready to install"))
        {
            var next = page.FindAll("button").Single(b => b.TextContent.Trim() == "Next");
            next.HasAttribute("disabled").Should().BeFalse();
            next.Click();
        }

        page.Markup.Should().Contain("Software disclaimer");
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Start installation")
            .HasAttribute("disabled").Should().BeTrue("nothing has been accepted yet");

        page.Find(".checkbox input").Change(true);

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Start installation")
            .HasAttribute("disabled").Should().BeFalse();
    }

    private static InstallationConfiguration ContentWorkload()
    {
        var w = new InstallationConfiguration { Id = WorkloadId, Name = "Krea-2-Turbo" };
        w.Repository.Type = RepositoryType.ComfyUI;
        w.Repository.RepositoryUrl = "https://github.com/comfyanonymous/ComfyUI";
        w.Vram.VramProfiles = "8,12,16";
        w.ModelDownloads.Add(new ModelDownload { Name = "VAE", Destination = @"models\vae", Url = "https://h.invalid/ae.safetensors" });
        w.Workflows.Add(new ComfUIWorkflow { Name = "1.Text2Image" });
        return w;
    }

    /// <summary>Registers the content workload with a registry that mirrors production's Content stage.</summary>
    private Mock<IUserSettingsRepository>? _contentSettings;

    private Mock<IInstallSession> RegisterContent(Mock<IModelPresenceScanner> scanner, IWizardModule? extra = null)
    {
        var workload = ContentWorkload();
        var settings = _contentSettings = new Mock<IUserSettingsRepository>();
        settings.Setup(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new UserSettings
            {
                // The real PreInstallationService validates this path against the filesystem
                // (InstallFolderModule.CheckTargetFolder) -- a hard-coded "C:\Installs" fails on a
                // developer machine that already has a non-empty folder there. A fresh per-test temp
                // folder is always empty and never collides across parallel test runs.
                DefaultTargetInstallFolder = Path.Combine(Path.GetTempPath(), $"dn-page-{Guid.NewGuid():N}")
            });

        var source = new Mock<IWorkloadSource>();
        source.Setup(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([workload]);
        source.Setup(s => s.GetLamaCppWheelsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var session = new Mock<IInstallSession>();
        session.SetupGet(s => s.Phase).Returns(InstallPhase.Idle);
        session.SetupGet(s => s.LogLines).Returns([]);
        session.Setup(s => s.Tail(It.IsAny<int>())).Returns([]);
        session.SetupGet(s => s.ReportRows).Returns([]);

        var preflight = new Mock<IModelPreflight>();
        preflight.Setup(p => p.RunAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreflightResult(true, null));

        var estimator = new Mock<IDiskSpaceEstimator>();
        estimator.Setup(e => e.EstimateAsync(It.IsAny<DiskSpaceRequest>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DiskSpaceEstimate(1, 2, true, []));

        Services.AddSingleton(source.Object);
        // The page asks the software's SoftwareEntry whether its tile came straight here.
        Services.AddSingleton<GalleryBuilder>();
        Services.AddSingleton(session.Object);
        Services.AddSingleton(preflight.Object);
        Services.AddSingleton(Mock.Of<IUserPrompt>());
        Services.AddSingleton(new WorkloadPicks());
        Services.AddSingleton(Mock.Of<IFolderPicker>());
        Services.AddSingleton(Mock.Of<IPostInstallActions>());
        Services.AddSingleton(Mock.Of<IClipboard>());

        // The install stage hands its log box to a script; bUnit runs no JavaScript, so the module
        // is planned rather than executed.
        JSInterop.SetupModule("./js/install-log.js")
            .SetupModule("follow", _ => true)
            .SetupVoid("dispose", _ => true)
            .SetVoidResult();

        // The wizard now wears the same <ScreenShell> as the screens before it, and the shell
        // hosts <FeedbackDialog> -- which resolves this at construction even while closed.
        Services.AddSingleton(Mock.Of<IFeedbackReportingService>());
        Services.AddSingleton(OfflineCommunityLinks.Cache());
        Services.AddSingleton(OfflineServerMessages.Cache());
        UpdateSignals.Register(Services);
        Services.AddSingleton<ICatalogProvenance>(_provenance);
        Services.AddSingleton(new WizardModuleRegistry(() =>
        [
            new InstallFolderModule(settings.Object, new PreInstallationService()) { AnswerWait = TimeSpan.FromSeconds(30) },
            new ComfyFoldersModule(settings.Object),
            new VramProfileModule(),
            new ModelSelectionModule(scanner.Object, estimator.Object) { ScanWait = TimeSpan.FromSeconds(30) },
            new WorkflowSelectionModule(),
            new ShortcutsModule(),
            new DisclaimerModule(),
            .. (extra is null ? Array.Empty<IWizardModule>() : [extra]),
        ]));

        return session;
    }

    private static Mock<IModelPresenceScanner> EmptyScanner()
    {
        var scanner = new Mock<IModelPresenceScanner>();
        scanner.Setup(s => s.Scan(It.IsAny<ModelScanRequest>())).Returns([]);
        return scanner;
    }

    [Fact]
    public async Task A_save_that_finishes_after_the_page_left_does_not_advance_the_kept_wizard()
    {
        // #45 shares one run between the page that left and the one that comes back. Next on the
        // old page, still saving, must not move the run the new page shows: the user's next Next
        // would then land two stages on, past one they never saw.
        RegisterContent(EmptyScanner());
        var saving = new TaskCompletionSource<UserSettings>();
        _contentSettings!.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>())).Returns(saving.Task);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        var target = Services.GetRequiredService<ReturnTarget>();
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        var kept = target.WizardInProgress!;

        await DisposeComponentsAsync();
        saving.SetResult(new UserSettings());

        // The old page carries on off the test's thread, with nothing to wait on when it does the
        // right thing. Without the guard it advances within milliseconds; a second is ample.
        SpinWait.SpinUntil(() => kept.Run.CurrentStage != WizardStage.Location, TimeSpan.FromSeconds(1));
        kept.Run.CurrentStage.Should().Be(WizardStage.Location);
    }

    [Fact]
    public async Task A_wizard_left_while_preparing_is_not_kept()
    {
        // The home shell remembered "/" before this page finished building, so nothing released
        // it; keeping it afterwards would hold a wizard no screen leads back to.
        Register(Workload());
        var reading = new TaskCompletionSource<IReadOnlyList<InstallationConfiguration>>();
        var source = new Mock<IWorkloadSource>();
        source.Setup(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>())).Returns(reading.Task);
        Services.AddSingleton(source.Object);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");
        Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        var target = Services.GetRequiredService<ReturnTarget>();

        await DisposeComponentsAsync();
        reading.SetResult([Workload()]);

        // Nothing to wait on when it does the right thing; a kept wizard would appear within ms.
        SpinWait.SpinUntil(() => target.WizardInProgress is not null, TimeSpan.FromSeconds(1));
        target.WizardInProgress.Should().BeNull();
    }

    /// <summary>A wizard left on a side trip and come Back to, with its GPU probe still running.</summary>
    private async Task<(ReturnTarget Target, KeptWizard Kept, TaskCompletionSource<GpuDetectionResult> Probing)> ResumedWhileProbingAsync()
    {
        var probing = new TaskCompletionSource<GpuDetectionResult>();
        var gpu = new Mock<IGpuDetectionService>();
        gpu.SetupSequence(g => g.DetectAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new GpuDetectionResult(GpuDetectionState.NoNvidiaGpu))
            .Returns(probing.Task);
        RegisterContent(EmptyScanner(), new GpuPreflightModule(gpu.Object));
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");
        Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        var target = Services.GetRequiredService<ReturnTarget>();
        await DisposeComponentsAsync();                       // the side trip
        var kept = target.WizardInProgress!;
        kept.Should().NotBeNull();
        Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));   // Back: resume, probe blocks
        return (target, kept, probing);
    }

    [Fact]
    public async Task A_wizard_left_again_while_its_resume_probes_run_stays_kept()
    {
        // Round 4: the probes take a second or two (nvidia-smi, then WMI) with the wizard already on
        // screen, and the page kept the wizard only after them. Licences, Back, Licences again within
        // that time dropped every answer -- the #45 bug in a smaller window. A resumed wizard has
        // answers, so it is kept before the probes.
        var (target, kept, probing) = await ResumedWhileProbingAsync();
        target.WizardInProgress.Should().NotBeNull("kept before the probes, not after them");

        await DisposeComponentsAsync();                       // left again while probing
        probing.SetResult(new GpuDetectionResult(GpuDetectionState.CudaCapable));

        // Nothing to wait on when it does the right thing; the probe's continuation runs within ms.
        SpinWait.SpinUntil(() => target.WizardInProgress is null, TimeSpan.FromSeconds(1));
        target.WizardInProgress.Should().NotBeNull().And.Subject.As<KeptWizard>().Run.Should().BeSameAs(kept.Run);
    }

    [Fact]
    public async Task A_flow_screen_visited_while_the_resume_probes_run_releases_the_wizard_for_good()
    {
        // The counterpart: moving on in the flow during the probes releases the wizard through
        // Remember, and the probes' end must not keep it again (nor a run a Next took to Install).
        var (target, _, probing) = await ResumedWhileProbingAsync();

        target.Remember("software/comfyui");                  // home -> a software screen, meanwhile
        await DisposeComponentsAsync();
        probing.SetResult(new GpuDetectionResult(GpuDetectionState.CudaCapable));

        SpinWait.SpinUntil(() => target.WizardInProgress is not null, TimeSpan.FromSeconds(1));
        target.WizardInProgress.Should().BeNull();
    }

    [Fact]
    public async Task A_preflight_that_finishes_after_the_page_left_starts_nothing_and_throws_nothing()
    {
        // Round 4: Confirm's Next read _pageCts.Token again after awaiting the preflight. A side trip
        // in that gap had disposed the source, and the read threw ObjectDisposedException out of the
        // event handler, which takes the circuit down.
        RegisterContent(EmptyScanner());
        Services.AddSingleton(Mock.Of<IMismatchedFilePrompt>());
        var preflightTcs = new TaskCompletionSource<PreflightResult>();
        Mock.Get(Services.GetRequiredService<IModelPreflight>())
            .Setup(p => p.RunAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()))
            .Returns(preflightTcs.Task);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        var target = Services.GetRequiredService<ReturnTarget>();
        while (!page.Markup.Contains("Ready to install"))
            page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        page.Find(".checkbox input").Change(true); // disclaimer
        var kept = target.WizardInProgress!;
        var start = page.FindAll("button").Single(b => b.TextContent.Trim() == "Start installation").ClickAsync(new MouseEventArgs());

        await DisposeComponentsAsync();                       // the side trip, mid-preflight
        preflightTcs.SetResult(new PreflightResult(true, null));
        await start;

        // A throw out of an event handler is routed to the renderer, not to the click's task.
        Renderer.UnhandledException.IsCompleted.Should().BeFalse("nothing threw out of the event handler");
        kept.Run.CurrentStage.Should().Be(WizardStage.Confirm, "the kept run is not advanced by a page that left");
        target.InstallOnScreen.Should().BeNull();
    }

    [Fact]
    public async Task A_wizard_resumed_after_a_side_trip_scans_for_models_again()
    {
        // Files may have come or gone while the user read Licences; the panel must not show the
        // "already downloaded" rows from before (the preflight at Confirm rescans for the install).
        var scanner = EmptyScanner();
        RegisterContent(scanner);
        Services.GetRequiredService<NavigationManager>().NavigateTo($"/install/{WorkloadId}");
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        page.Find(".advanced-toggle").Click();
        page.WaitForAssertion(() => page.FindComponents<ModelSelectionPanel>().Should().NotBeEmpty());
        await DisposeComponentsAsync();
        var scansBefore = scanner.Invocations.Count(i => i.Method.Name == nameof(IModelPresenceScanner.Scan));

        var back = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        back.Find(".advanced-toggle").Click();

        back.WaitForAssertion(() =>
            scanner.Invocations.Count(i => i.Method.Name == nameof(IModelPresenceScanner.Scan)).Should().BeGreaterThan(scansBefore));
    }

    [Fact]
    public void The_content_stage_renders_its_three_panels_with_the_Changed_callback_wired()
    {
        // Ruling 31 from slice 1: the Changed wiring in RenderModule is what lets a panel edit
        // re-render this page. Deleting any of these three lines leaves every panel test green.
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        // Location (folder pre-filled from settings) -> Content.
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        page.Find(".advanced-toggle").Click();

        page.FindComponent<VramProfilePanel>().Instance.Changed.HasDelegate.Should().BeTrue();
        page.FindComponent<ModelSelectionPanel>().Instance.Changed.HasDelegate.Should().BeTrue();
        page.FindComponent<WorkflowSelectionPanel>().Instance.Changed.HasDelegate.Should().BeTrue();
    }

    [Fact]
    public void Leaving_the_Location_stage_saves_the_folder_settings()
    {
        // The classic installer's Folder Settings window had a Save button; here the answers on
        // the folders page are remembered when the user moves on from it.
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.Find("input[data-role='use-library']").Change(true);   // the section only exists with the switch on (#15)
        page.Find("[data-role='library']").Input(@"D:\Models");      // and on needs a library (#47)
        page.Find(".advanced-toggle").Click();
        page.Find("[data-folder-key='loras']").Input("MyLoras");

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();

        // Every Location module saves (install folder first, then the ComfyUI folders), and Moq
        // evaluates the predicate against the shared settings object as it is now.
        _contentSettings!.Verify(s => s.SaveAsync(
            It.Is<UserSettings>(u => u.DefaultLorasFolder == "MyLoras"),
            It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public void A_settings_file_that_cannot_be_written_shows_a_notice_but_does_not_block_the_wizard()
    {
        RegisterContent(EmptyScanner());
        _contentSettings!.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("disk full"));
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();

        page.FindComponent<VramProfilePanel>().Should().NotBeNull("the answers still apply to this run");
        page.Markup.Should().Contain("could not be saved").And.Contain("disk full");
    }

    [Fact]
    public void A_settings_notice_does_not_follow_the_user_past_the_next_stage()
    {
        // Review finding: the "could not be saved" line stayed on screen through Content, System
        // and Confirm, where it read as a live problem with the screen in front of the user.
        RegisterContent(EmptyScanner());
        _contentSettings!.Setup(s => s.SaveAsync(It.IsAny<UserSettings>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new IOException("disk full"));
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();   // Location -> Content
        page.Markup.Should().Contain("could not be saved");

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();   // Content -> System
        page.Markup.Should().NotContain("could not be saved");

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Back").Click();   // System -> Content
        page.Markup.Should().NotContain("could not be saved");
    }

    [Fact]
    public void Leaving_the_Location_stage_remembers_the_install_folder_too()
    {
        // Review finding: only the ComfyUI folders were saved; the install folder itself, the one
        // answer every workload type asks, was never remembered.
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        var chosen = Path.Combine(Path.GetTempPath(), $"dn-remember-{Guid.NewGuid():N}");
        page.Find(".path-row input").Input(chosen + " ");

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();

        _contentSettings!.Verify(s => s.SaveAsync(
            It.Is<UserSettings>(u => u.DefaultTargetInstallFolder == chosen),
            It.IsAny<CancellationToken>()), Times.AtLeastOnce);
    }

    [Fact]
    public void Every_stage_persists_its_modules_on_Next_not_only_Location()
    {
        // Review finding: IWizardModule.PersistAsync promised "called when the user leaves the
        // module's stage" but the page only called it on Location.
        var remembering = new RememberingContentModule();
        RegisterContent(EmptyScanner(), remembering);
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();   // Location -> Content
        remembering.Persisted.Should().Be(0, "it is a Content module; leaving Location is not its moment");

        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();   // Content -> System

        remembering.Persisted.Should().Be(1);
    }

    /// <summary>A Content-stage module that only wants to be asked to persist.</summary>
    private sealed class RememberingContentModule : IWizardModule
    {
        public int Persisted { get; private set; }
        public string Id => "remembering";
        public WizardStage Stage => WizardStage.Content;
        public int Order => 99;
        public WorkloadCapability Satisfies => WorkloadCapability.None;
        public bool AppliesTo(WizardSelection selection) => true;
        public Task InitializeAsync(WizardSelection selection, CancellationToken ct = default) => Task.CompletedTask;
        public void Contribute(InstallationOptionsDraft draft) { }
        public ModuleValidation Validate() => ModuleValidation.Ok();
        public Task PersistAsync(CancellationToken ct = default) { Persisted++; return Task.CompletedTask; }
    }

    [Fact]
    public void The_install_folder_message_is_shown_once_inside_its_panel_not_under_the_buttons()
    {
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.Find("input").Input("");

        var errors = page.FindAll(".validation-error");
        errors.Should().ContainSingle().Which.TextContent.Should().Contain("Choose a folder");
        page.FindAll(".panel .validation-error").Should().ContainSingle();
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public void A_folders_page_message_is_shown_once_inside_its_panel_not_under_the_buttons()
    {
        // PR #47 review round 2: under the buttons the message sat below the whole model panel,
        // off screen on a short window, with Next greyed and no visible reason.
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        Button(page, "Next").HasAttribute("disabled").Should().BeFalse("both switches start off");

        page.Find("input[data-role='use-output']").Change(true);

        page.FindAll(".validation-error").Should().ContainSingle()
            .Which.TextContent.Should().Contain("Choose an output folder");
        page.FindAll("[data-role='output-panel'] .validation-error").Should().ContainSingle();
        Button(page, "Next").HasAttribute("disabled").Should().BeTrue();

        page.Find("[data-role='output']").Input(@"D:\Renders");

        page.FindAll(".validation-error").Should().BeEmpty();
        Button(page, "Next").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public void A_module_that_does_not_show_its_own_message_gets_it_under_the_buttons()
    {
        // PR #47 review round 3: the page used to name the two modules that show their own
        // message. Now each module says so; one that does not (the default) is still listed.
        RegisterContent(EmptyScanner(), new UnansweredLocationModule());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        page.FindAll(".validation-error").Should().ContainSingle()
            .Which.TextContent.Should().Be(UnansweredLocationModule.Message);
        page.FindAll(".panel .validation-error").Should().BeEmpty();
        Button(page, "Next").HasAttribute("disabled").Should().BeTrue();
    }

    /// <summary>A Location-stage module with no panel of its own and a question left open.</summary>
    private sealed class UnansweredLocationModule : IWizardModule
    {
        public const string Message = "Answer the unanswered question.";
        public string Id => "unanswered";
        public WizardStage Stage => WizardStage.Location;
        public int Order => 99;
        public WorkloadCapability Satisfies => WorkloadCapability.None;
        public bool AppliesTo(WizardSelection selection) => true;
        public Task InitializeAsync(WizardSelection selection, CancellationToken ct = default) => Task.CompletedTask;
        public void Contribute(InstallationOptionsDraft draft) { }
        public ModuleValidation Validate() => ModuleValidation.Error(Message);
    }

    private static AngleSharp.Dom.IElement Button(IRenderedComponent<InstallPage> page, string text) =>
        page.FindAll("button").Single(b => b.TextContent.Trim() == text);

    [Fact]
    public void The_content_stage_shows_only_the_memory_panel_until_advanced_is_opened()
    {
        // First look is the one question everybody has to answer. Models and workflows are all
        // ticked by default, so they sit behind Advanced with a summary on the closed bar.
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();

        page.FindComponents<VramProfilePanel>().Should().ContainSingle();
        page.FindComponents<ModelSelectionPanel>().Should().BeEmpty();
        page.FindComponents<WorkflowSelectionPanel>().Should().BeEmpty();
        var toggle = page.Find(".advanced-toggle");
        toggle.TextContent.Should().Contain("Advanced").And.Contain("1 of 1 models").And.Contain("1 of 1 workflows");

        toggle.Click();

        page.FindComponents<ModelSelectionPanel>().Should().ContainSingle();
        page.FindComponents<WorkflowSelectionPanel>().Should().ContainSingle();
    }

    [Fact]
    public void The_confirm_stage_button_reads_Start_installation()
    {
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Next", "earlier stages still say Next");

        while (!page.Markup.Contains("Ready to install"))
            page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();

        page.FindAll("button").Should().Contain(b => b.TextContent.Trim() == "Start installation");
        page.FindAll("button").Should().NotContain(b => b.TextContent.Trim() == "Next");
    }

    [Fact]
    public void Changing_the_tier_rescans_the_models_through_the_page()
    {
        // End to end: VRAM panel -> Changed -> page re-render -> ModelSelectionPanel notices -> rescan.
        var scanner = EmptyScanner();
        RegisterContent(scanner);
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        page.Find(".advanced-toggle").Click();
        var scansBefore = scanner.Invocations.Count(i => i.Method.Name == nameof(IModelPresenceScanner.Scan));

        page.Find("select").Change("16");

        // The scan now runs off the render thread, so the rescan lands a beat after the change.
        page.WaitForAssertion(() =>
        {
            page.FindComponent<ModelSelectionPanel>().Instance.Module.LastScannedTier.Should().Be(16);
            scanner.Invocations.Count(i => i.Method.Name == nameof(IModelPresenceScanner.Scan)).Should().BeGreaterThan(scansBefore);
        });
    }

    [Fact]
    public async Task A_dismissed_preflight_keeps_the_user_on_Confirm()
    {
        RegisterContent(EmptyScanner());
        Services.AddSingleton(Mock.Of<IMismatchedFilePrompt>());
        var preflight = Services.GetRequiredService<IModelPreflight>();
        Mock.Get(preflight).Setup(p => p.RunAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreflightResult(false, null));
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        // Location -> Content -> System -> Confirm.
        while (!page.Markup.Contains("Ready to install"))
            page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        page.Find(".checkbox input").Change(true); // disclaimer

        await page.FindAll("button").Single(b => b.TextContent.Trim() == "Start installation").ClickAsync(new MouseEventArgs());

        page.Markup.Should().Contain("Ready to install", "a dismissed dialog must not advance");
        page.Markup.Should().Contain("Nothing has started");
        page.Markup.Should().NotContain("mismatched", "that word isn't in the dialog they just closed");
        page.Markup.Should().NotContain("Installing");
    }

    // Found in a real run of 3.0.13: the page handed the stage the NAME of its field, so every run
    // showed the text "_runNotice" under the heading and the preflight's notice never appeared.
    [Theory]
    [InlineData("x.safetensors is incomplete, so this run replaces it.")]
    [InlineData(null)]
    public async Task The_running_stage_shows_what_the_preflight_said_and_nothing_else(string? notice)
    {
        var session = RegisterContent(EmptyScanner());
        var phase = InstallPhase.Idle;
        session.SetupGet(s => s.Phase).Returns(() => phase);
        session.Setup(s => s.StartAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()))
            .Callback(() => phase = InstallPhase.Running).Returns(Task.CompletedTask);
        Services.AddSingleton(Mock.Of<IMismatchedFilePrompt>());
        var preflight = Services.GetRequiredService<IModelPreflight>();
        Mock.Get(preflight).Setup(p => p.RunAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new PreflightResult(true, null, notice));
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        while (!page.Markup.Contains("Ready to install"))
            page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        page.Find(".checkbox input").Change(true); // disclaimer
        await page.FindAll("button").Single(b => b.TextContent.Trim() == "Start installation").ClickAsync(new MouseEventArgs());

        page.WaitForAssertion(() =>
        {
            phase.Should().Be(InstallPhase.Running, "the stage started the run");
            session.Raise(s => s.Changed += null);
            if (notice is null) page.FindAll("[data-role=run-notice]").Should().BeEmpty();
            else page.Find("[data-role=run-notice]").TextContent.Should().Be(notice);
        });
        page.Markup.Should().NotContain("_runNotice");
    }

    // PR #43 review: the report must name the catalog the workload was read from. A channel switch
    // from the top bar can apply another catalog while the wizard is open, so the line is taken
    // when the wizard reads the workload and travels with the plan.
    [Fact]
    public async Task The_plan_carries_the_catalog_read_with_the_workload_not_one_read_at_install()
    {
        RegisterContent(EmptyScanner());
        Services.AddSingleton(Mock.Of<IMismatchedFilePrompt>());
        WizardPlan? started = null;
        var preflight = Services.GetRequiredService<IModelPreflight>();
        Mock.Get(preflight).Setup(p => p.RunAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()))
            .Callback((WizardPlan plan, CancellationToken _) => started = plan)
            .ReturnsAsync(new PreflightResult(false, null));
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));
        _provenance.Reads.Should().Be(1, "taken with the workload, when the wizard opened");

        _provenance.Describe = () => "Catalog v5 (Stable, 51e1684)";   // a switch applied Stable meanwhile
        while (!page.Markup.Contains("Ready to install"))
            page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        page.Find(".checkbox input").Change(true); // disclaimer
        await page.FindAll("button").Single(b => b.TextContent.Trim() == "Start installation").ClickAsync(new MouseEventArgs());

        started.Should().NotBeNull();
        started!.Selection.Catalog.Should().Be(new InstalledCatalogReading("Catalog v6 (Preview, 2df647e)", false));
    }

    [Fact]
    public async Task A_second_Next_while_the_preflight_is_running_is_ignored()
    {
        // A second click landing before the disabled="@_preflightBusy" render commits must not
        // dispatch a second preflight run -- the prompt service throws opening a second mismatch
        // dialog on top of the first.
        RegisterContent(EmptyScanner());
        Services.AddSingleton(Mock.Of<IMismatchedFilePrompt>());
        var preflightTcs = new TaskCompletionSource<PreflightResult>();
        var preflight = Services.GetRequiredService<IModelPreflight>();
        Mock.Get(preflight).Setup(p => p.RunAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()))
            .Returns(preflightTcs.Task);
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        // Location -> Content -> System -> Confirm.
        while (!page.Markup.Contains("Ready to install"))
            page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();
        page.Find(".checkbox input").Change(true); // disclaimer

        var next = page.FindAll("button").Single(b => b.TextContent.Trim() == "Start installation");
        var first = next.ClickAsync(new MouseEventArgs());
        var second = next.ClickAsync(new MouseEventArgs());

        preflightTcs.SetResult(new PreflightResult(true, null));
        await first;
        await second;

        Mock.Get(preflight).Verify(p => p.RunAsync(It.IsAny<WizardPlan>(), It.IsAny<CancellationToken>()), Times.Once);
        page.Markup.Should().Contain("Installing");
    }

    [Fact]
    public void The_confirm_summary_reports_tier_models_and_workflows()
    {
        RegisterContent(EmptyScanner());
        var page = Render<InstallPage>(p => p.Add(x => x.WorkloadId, WorkloadId));

        while (!page.Markup.Contains("Ready to install"))
            page.FindAll("button").Single(b => b.TextContent.Trim() == "Next").Click();

        page.Markup.Should().Contain("8 GB").And.Contain("1 of 1 selected");
    }
}

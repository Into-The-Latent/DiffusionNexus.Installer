using Bunit;
using DiffusionNexus.Installer.Core.Catalog;
using DiffusionNexus.Installer.Core.Gallery;
using DiffusionNexus.Installer.Core.Updates;
using DiffusionNexus.Installer.Core.Wizard;
using DiffusionNexus.Installer.Electron.Components.Pages;
using DiffusionNexus.Installer.Electron.Services;
using DiffusionNexus.Installer.SDK.Catalog;
using DiffusionNexus.Installer.SDK.Catalog.Updates;
using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.Entities;
using DiffusionNexus.Installer.SDK.Models.Enums;
using DiffusionNexus.Installer.SDK.Shared.Services;
using DiffusionNexus.Installer.SDK.Shared.Services.Feedback;
using DiffusionNexus.Installer.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Moq;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Components;

public class WelcomePageTests : BunitContext
{
    private readonly (StubCatalogUpdateCoordinator Catalog, UpdaterLog App) _signals;

    public WelcomePageTests()
    {
        // Welcome wraps itself in <ScreenShell>, which hosts <FeedbackDialog> (it only renders
        // markup when opened), so the page still needs IFeedbackReportingService resolvable at
        // construction time.
        Services.AddSingleton(Mock.Of<IFeedbackReportingService>());
        Services.AddSingleton(OfflineCommunityLinks.Cache());
        Services.AddSingleton(OfflineServerMessages.Cache());
        _signals = UpdateSignals.Register(Services);

        // The software strip watches itself through wwwroot/js/jukebox.js once its cards exist.
        // Planned here rather than per test because every render that produces cards makes the
        // call, and bUnit's strict mode throws on an unplanned one.
        _jukebox = JSInterop.SetupModule("./js/jukebox.js");
        _jukebox.SetupVoid("step", _ => true).SetVoidResult();

        // `observe` hands back a handle object with a dispose() on it. To bUnit anything returning
        // an IJSObjectReference is a module, so the handle is set up as one.
        _jukebox.SetupModule("observe", _ => true).SetupVoid("dispose", _ => true).SetVoidResult();
    }

    private readonly BunitJSModuleInterop _jukebox;

    /// <summary>
    /// Plays the part of jukebox.js reporting what is hidden on each side, which is the only way
    /// the page ever learns it: a wheel, a resize and a button click all arrive here.
    /// </summary>
    private static Task Report(IRenderedComponent<Welcome> cut, int hiddenBefore, int hiddenAfter) =>
        cut.InvokeAsync(() => cut.Instance.OnEdgesChanged(new JukeboxEdges(hiddenBefore, hiddenAfter)));

    private static InstallationConfiguration Workload(RepositoryType software, string name) => new()
    {
        Id = Guid.NewGuid(),
        Name = name,
        WorkflowType = WorkflowType.Image,
        Repository = new MainRepositorySettings { Type = software }
    };

    private void Arrange(params InstallationConfiguration[] workloads)
    {
        var source = new Mock<IWorkloadSource>();
        source.Setup(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>()))
              .ReturnsAsync(workloads);
        source.SetupGet(s => s.Diagnostics).Returns(Array.Empty<CatalogDiagnostic>());

        var gallery = new GalleryBuilder(source.Object, new WizardModuleRegistry(() => []));
        Services.AddSingleton(source.Object);
        Services.AddSingleton(gallery);
        Services.AddSingleton(new SoftwareGalleryBuilder(gallery));
    }

    [Fact]
    public void One_new_tile_directly_after_ComfyUI()
    {
        Arrange(
            Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"),
            Workload(RepositoryType.ComfyUI, "Ideogram-4.0"),
            Workload(RepositoryType.Fooocus, "Fooocus"));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().HaveCount(3));
        var tile = cut.FindAll(".software-card")[1];
        tile.QuerySelector("a")!.GetAttribute("href").Should().Be("/existing");
        tile.QuerySelector(".software-card-name")!.TextContent.Should().Be("Update ComfyUI or Download Models");
        var art = tile.QuerySelector(".software-card-art img")!;
        art.GetAttribute("src").Should().Be("img/software/update-or-download.jpg",
            "a second ComfyUI logo beside the first reads as a duplicate tile");
        art.GetAttribute("alt").Should().Be("Update or Download", "that is what the picture says");
        cut.FindAll("a[href='/existing']").Should().ContainSingle("the owner allows at most one new tile");
    }

    [Fact]
    public void No_tile_without_ComfyUI()
    {
        Arrange(Workload(RepositoryType.Fooocus, "Fooocus"));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().ContainSingle());
        cut.FindAll("a[href='/existing']").Should().BeEmpty();
    }

    [Fact]
    public void Shows_the_banner_and_the_title()
    {
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() =>
            cut.Find(".welcome-banner img").GetAttribute("src").Should().Be("img/banner.jpg"));
        cut.Find(".welcome-title").TextContent.Should().Contain("Easy Workload Installer");
    }

    [Fact]
    public void Renders_one_card_per_software_the_catalog_contains()
    {
        Arrange(
            Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"),
            Workload(RepositoryType.ComfyUI, "Ideogram-4.0"),
            Workload(RepositoryType.Fooocus, "Fooocus"));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().HaveCount(3, "ComfyUI, its Update or Download tile, Fooocus"));
        cut.Markup.Should().Contain("ComfyUI").And.Contain("Fooocus");
        cut.Markup.Should().NotContain("Automatic 1111", "no A1111 workload is in this catalog");
    }

    [Fact]
    public void A_multi_workload_software_links_to_its_workload_screen()
    {
        Arrange(
            Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"),
            Workload(RepositoryType.ComfyUI, "Ideogram-4.0"));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() =>
            cut.Find(".software-card a").GetAttribute("href").Should().Be("/software/ComfyUI"));
        cut.Find(".software-card-count").TextContent.Should().Contain("2 workloads");
    }

    [Fact]
    public void A_single_workload_software_offers_the_workload_directly()
    {
        var fooocus = Workload(RepositoryType.Fooocus, "Fooocus");
        Arrange(fooocus);

        var cut = Render<Welcome>();

        // No /software/Fooocus link: a screen offering a choice of one should not exist. The whole
        // card is the actuator, exactly as it is for a multi-workload software -- five of the six
        // cards take this path, so a card whose only clickable pixel is a small button would make
        // "not clickable" the majority behaviour.
        cut.WaitForAssertion(() => cut.FindAll("a[href='/software/Fooocus']").Should().BeEmpty());
        cut.Find(".software-card > a").GetAttribute("href").Should().Be($"/install/{fooocus.Id}");
        cut.Find(".software-card-count").TextContent.Should().Contain("straight to setup");
    }

    [Fact]
    public void Shows_the_artwork_that_ships_for_a_software()
    {
        // The logo is resolved by this component from Type -- the paths live in the Electron
        // project next to the files they name, not on SoftwareEntry -- so the card is where the
        // wiring can actually be checked.
        Arrange(Workload(RepositoryType.Fooocus, "Fooocus"));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.Find(".software-card-art img")
            .GetAttribute("src").Should().Be("img/software/fooocus.jpg"));
        cut.FindAll(".software-card-art-fallback").Should().BeEmpty();
    }

    [Fact]
    public void Does_not_promise_setup_on_a_card_that_goes_nowhere()
    {
        // Same fixture as the test below, asserting the half it never looked at. CardHref already
        // returns null for a single uninstallable workload, so the card renders with NO anchor --
        // and used to read "straight to setup" directly above the reason it cannot be set up.
        var fooocus = Workload(RepositoryType.Fooocus, "Fooocus");
        fooocus.ModelDownloads.Add(new ModelDownload
        {
            Name = "checkpoint",
            Url = "https://example.com/model.safetensors"
        });

        Arrange(fooocus);

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().ContainSingle());

        var count = cut.Find(".software-card-count").TextContent.Trim();
        count.Should().NotContain("straight to setup", "this card has no anchor to take anyone anywhere");
        count.Should().Be("1 workload", "and \"1 workloads\" is not a thing anyone should have to read");
    }

    [Fact]
    public void Keeps_a_software_whose_only_workload_cannot_be_installed()
    {
        // A populated ModelDownloads list is one of WorkloadCapabilities.Blocking -- with no
        // modules registered nothing can satisfy it, so this workload is genuinely uninstallable,
        // not merely dressed up to look that way.
        var fooocus = Workload(RepositoryType.Fooocus, "Fooocus");
        fooocus.ModelDownloads.Add(new ModelDownload
        {
            Name = "checkpoint",
            Url = "https://example.com/model.safetensors"
        });

        // Verify by construction: if this fixture ever stopped being blocking, this assertion
        // catches it instead of the test silently exercising the installable branch below.
        new WizardModuleRegistry(() => []).IsInstallable(fooocus).Should().BeFalse();

        Arrange(fooocus);

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().ContainSingle());
        cut.Find(".software-card-unavailable").TextContent.Should().NotBeNullOrWhiteSpace();

        // No anchor at all: there must be no click-through to an install that cannot succeed, and
        // app.css gates the hover cue on `.software-card:has(> a)`, so this is also what stops the
        // card advertising a target it does not have.
        cut.FindAll(".software-card a").Should().BeEmpty();
        cut.Find(".software-card").ClassName.Should().Contain("software-card-disabled");
    }

    [Fact]
    public void The_software_cards_sit_in_one_scrollable_strip()
    {
        // One row, not a wrapping grid: the second row is what pushed the community links off a
        // 16:9 window.
        Arrange(
            Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"),
            Workload(RepositoryType.Fooocus, "Fooocus"),
            Workload(RepositoryType.AceStep, "ACE-Step-1.5"));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.FindAll(".jukebox-track .software-card").Should().HaveCount(4));
        cut.FindAll(".software-grid").Should().BeEmpty("the grid is what wrapped");
        cut.FindAll(".jukebox-arrow").Should().HaveCount(2);
    }

    [Fact]
    public void The_page_starts_watching_the_strip_once_it_has_cards_to_watch()
    {
        // Nothing to observe on the "Loading the catalog..." render, so this cannot be keyed on
        // firstRender -- the catalog read is awaited, so the first render has no track in it.
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"), Workload(RepositoryType.Fooocus, "Fooocus"));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => JSInterop.Invocations["observe"].Should().ContainSingle());

        // Until the browser has counted, nothing is known to be hidden on either side, so neither
        // arrow may claim that something is.
        cut.FindAll(".jukebox-arrow").Should().HaveCount(2).And.OnlyContain(a => a.HasAttribute("disabled"));
        cut.FindAll(".jukebox-arrow-count").Should().BeEmpty();
    }

    [Fact]
    public async Task Both_arrows_go_dead_when_every_software_already_fits()
    {
        // A button that cannot do anything must not look like it can. Only the browser knows
        // whether the strip overflows -- a card count cannot answer it -- so the page takes that
        // answer and does not compute one.
        Arrange(Workload(RepositoryType.Fooocus, "Fooocus"));
        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => cut.FindAll(".jukebox-arrow").Should().HaveCount(2));

        await Report(cut, hiddenBefore: 0, hiddenAfter: 0);

        cut.FindAll(".jukebox-arrow").Should().OnlyContain(a => a.HasAttribute("disabled"));
        cut.FindAll(".jukebox-arrow-count").Should().BeEmpty();
    }

    [Fact]
    public async Task The_arrows_follow_the_strip_even_when_nothing_was_clicked()
    {
        // A wheel, a trackpad and a resized window all move the strip or change how much of it
        // fits, without any click. Reading the position once per click would leave the buttons
        // claiming something the strip stopped agreeing with.
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"), Workload(RepositoryType.Fooocus, "Fooocus"));
        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => cut.FindAll(".jukebox-arrow").Should().HaveCount(2));

        await Report(cut, hiddenBefore: 1, hiddenAfter: 0);

        cut.FindAll(".jukebox-arrow")[0].HasAttribute("disabled").Should().BeFalse();
        cut.FindAll(".jukebox-arrow")[1].HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public async Task An_arrow_says_how_many_apps_are_hidden_on_its_side()
    {
        // The number is the hint that something is there at all: a wide window shows six whole
        // tiles and nothing of the seventh.
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"), Workload(RepositoryType.Fooocus, "Fooocus"));
        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => cut.FindAll(".jukebox-arrow").Should().HaveCount(2));

        await Report(cut, hiddenBefore: 0, hiddenAfter: 2);

        var arrows = cut.FindAll(".jukebox-arrow");
        arrows[1].QuerySelector(".jukebox-arrow-count")!.TextContent.Trim().Should().Be("+2");
        arrows[1].GetAttribute("aria-label").Should().Be("More software, 2 hidden");
        arrows[1].QuerySelector(".jukebox-arrow-count")!.GetAttribute("aria-hidden").Should().Be("true");
        arrows[0].QuerySelector(".jukebox-arrow-count").Should().BeNull("a dim arrow carries no number");
        arrows[0].GetAttribute("aria-label").Should().Be("Previous software");
        arrows[0].HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public async Task The_number_follows_the_strip_and_goes_when_everything_fits()
    {
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"), Workload(RepositoryType.Fooocus, "Fooocus"));
        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => cut.FindAll(".jukebox-arrow").Should().HaveCount(2));

        await Report(cut, hiddenBefore: 0, hiddenAfter: 2);
        await Report(cut, hiddenBefore: 1, hiddenAfter: 1);

        cut.FindAll(".jukebox-arrow-count").Select(c => c.TextContent.Trim()).Should().Equal("+1", "+1");
        cut.FindAll(".jukebox-arrow")[0].GetAttribute("aria-label").Should().Be("Previous software, 1 hidden");

        // A widened window: nothing is hidden any more, so nothing may still claim it.
        await Report(cut, hiddenBefore: 0, hiddenAfter: 0);

        cut.FindAll(".jukebox-arrow-count").Should().BeEmpty();
        cut.FindAll(".jukebox-arrow").Should().OnlyContain(a => a.HasAttribute("disabled"));
    }

    [Fact]
    public async Task A_count_below_zero_is_no_count()
    {
        // The script never sends one. If a later edit makes it, "+-1" must not reach the screen.
        Arrange(Workload(RepositoryType.Fooocus, "Fooocus"));
        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => cut.FindAll(".jukebox-arrow").Should().HaveCount(2));

        await Report(cut, hiddenBefore: -1, hiddenAfter: 0);

        cut.FindAll(".jukebox-arrow-count").Should().BeEmpty();
        cut.FindAll(".jukebox-arrow").Should().OnlyContain(a => a.HasAttribute("disabled"));
    }

    [Fact]
    public async Task Leaving_the_screen_detaches_the_listeners_it_attached()
    {
        // The scroll listener and the ResizeObserver live on the browser side and hold a reference
        // back to this component. Navigating between the welcome screen and a workload screen and
        // back is the app's most-travelled path, so leaking one per visit is not a slow leak.
        Arrange(Workload(RepositoryType.Fooocus, "Fooocus"));
        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => JSInterop.Invocations["observe"].Should().ContainSingle());

        await DisposeComponentsAsync();

        JSInterop.Invocations["dispose"].Should().ContainSingle();
    }

    [Fact]
    public async Task Clicking_an_arrow_pages_the_strip_in_that_direction()
    {
        Arrange(
            Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"),
            Workload(RepositoryType.Fooocus, "Fooocus"));

        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => JSInterop.Invocations["observe"].Should().ContainSingle());

        // Something hidden on both sides, or an arrow is disabled and there is nothing to click.
        await Report(cut, hiddenBefore: 1, hiddenAfter: 1);

        cut.FindAll(".jukebox-arrow")[1].Click();
        cut.FindAll(".jukebox-arrow")[0].Click();

        // 1 is forward and -1 is back, which are the directions the module's `step` expects. The
        // page deliberately applies no counts of its own here: the scroll is smooth and has not
        // landed yet, so anything read now would be the position being left, not the one being
        // reached.
        JSInterop.Invocations["step"].Select(i => i.Arguments[1]).Should().Equal(1, -1);
    }

    [Fact]
    public void Says_why_it_is_empty_rather_than_taking_the_app_down()
    {
        // This rule was written for the old gallery and still applies: a hard catalog failure
        // must report itself, not throw out of the component lifecycle.
        //
        // The mock is deliberately discriminating rather than returning the error list
        // unconditionally: Diagnostics is empty until GetInstallerWorkloadsAsync has actually been
        // invoked, and only populated afterwards. That is the real SDK's behaviour -- diagnostics
        // are produced during the load the build triggers -- and it is what makes this test able to
        // tell "read after the build" apart from "read before it": a page that read Diagnostics too
        // early would see the empty list and render "No workloads are available" instead of CAT001.
        var loaded = false;
        var source = new Mock<IWorkloadSource>();
        source.Setup(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>()))
              .Callback(() => loaded = true)
              .ReturnsAsync([]);
        source.SetupGet(s => s.Diagnostics).Returns(() => loaded
            ? new[] { new CatalogDiagnostic(CatalogDiagnosticSeverity.Error, "CAT001", "catalog.zip is corrupt", "catalog.zip") }
            : Array.Empty<CatalogDiagnostic>());

        var gallery = new GalleryBuilder(source.Object, new WizardModuleRegistry(() => []));
        Services.AddSingleton(source.Object);
        Services.AddSingleton(gallery);
        Services.AddSingleton(new SoftwareGalleryBuilder(gallery));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("CAT001").And.Contain("corrupt"));
    }

    [Fact]
    public void Reports_a_thrown_catalog_failure_instead_of_propagating_it()
    {
        // The try/catch around OnInitializedAsync exists for a hard failure, not just an empty
        // catalog -- a corrupt or locked catalog file can throw out of the SDK before it ever gets
        // to report a diagnostic. The page must show the message, not crash the component.
        var source = new Mock<IWorkloadSource>();
        source.Setup(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>()))
              .ThrowsAsync(new IOException("catalog.zip is locked"));
        source.SetupGet(s => s.Diagnostics).Returns(Array.Empty<CatalogDiagnostic>());

        var gallery = new GalleryBuilder(source.Object, new WizardModuleRegistry(() => []));
        Services.AddSingleton(source.Object);
        Services.AddSingleton(gallery);
        Services.AddSingleton(new SoftwareGalleryBuilder(gallery));

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.Markup.Should().Contain("catalog.zip is locked"));
    }

    [Fact]
    public void Shows_the_community_footer_and_the_top_bar_whatever_the_catalog_did()
    {
        var source = new Mock<IWorkloadSource>();
        source.Setup(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>())).ReturnsAsync([]);
        source.SetupGet(s => s.Diagnostics).Returns(Array.Empty<CatalogDiagnostic>());
        var gallery = new GalleryBuilder(source.Object, new WizardModuleRegistry(() => []));
        Services.AddSingleton(source.Object);
        Services.AddSingleton(gallery);
        Services.AddSingleton(new SoftwareGalleryBuilder(gallery));

        var cut = Render<Welcome>();

        // Moved up from the old gallery footer; must survive an empty catalog.
        cut.WaitForAssertion(() => cut.Find("a[href='/licenses']").Should().NotBeNull());
        cut.FindAll(".community-link").Should().HaveCount(CommunityLink.Defaults.Count);
    }

    private static string Notice => ".catalog-update-notice";

    [Fact]
    public void Announces_a_waiting_catalog_update_with_its_counts()
    {
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"));
        _signals.Catalog.LastCheck = CatalogChecks.Available(
            workloads: [CatalogChecks.WorkloadUpdated("A", "V1.0", "V1.1"), CatalogChecks.WorkloadAdded("B", "V1.0"), CatalogChecks.WorkloadRemoved("C", "V1.0")],
            workflows: [CatalogChecks.WorkflowAdded("W", "V1.0", "A")]);
        _signals.Catalog.Phase = CatalogUpdatePhase.Checked;

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() =>
        {
            var notice = cut.Find(Notice);
            notice.TextContent.Should().Contain("A catalog update is available: 3 workloads and 1 workflow changed.");
            notice.QuerySelector("a[href='/updates']")!.TextContent.Should().Be("Review and apply");
        });
    }

    [Fact]
    public void Announces_a_waiting_update_with_no_counts_when_only_shared_files_changed()
    {
        // A repositories.json / wheels.json-only push changes neither section's count, but it is
        // still an update worth taking -- "0 workloads and 0 workflows changed" reads as nothing
        // happened, which is the opposite of true.
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"));
        _signals.Catalog.LastCheck = CatalogChecks.Available(workloads: [], workflows: []);
        _signals.Catalog.Phase = CatalogUpdatePhase.Checked;

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() =>
        {
            var notice = cut.Find(Notice);
            notice.TextContent.Should().Contain("A catalog update is available.");
            notice.TextContent.Should().NotContain("0 workloads");
            notice.QuerySelector("a[href='/updates']")!.TextContent.Should().Be("Review and apply");
        });
    }

    [Fact]
    public void Points_at_the_app_update_when_the_catalog_needs_newer_software()
    {
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"));
        _signals.Catalog.LastCheck = CatalogChecks.Outcome(CatalogUpdateOutcome.RequiresNewerSoftware);
        _signals.Catalog.Phase = CatalogUpdatePhase.Checked;

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() =>
            cut.Find(Notice).TextContent.Should().Contain("Update the installer to receive it."));
    }

    [Theory]
    [InlineData(CatalogUpdateOutcome.UpToDate)]
    [InlineData(CatalogUpdateOutcome.Failed)]
    [InlineData(CatalogUpdateOutcome.OverrideActive)]
    public void Says_nothing_for_other_outcomes(CatalogUpdateOutcome outcome)
    {
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"));
        _signals.Catalog.LastCheck = CatalogChecks.Outcome(outcome, "boom");
        _signals.Catalog.Phase = CatalogUpdatePhase.Checked;

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().NotBeEmpty());
        cut.FindAll(Notice).Should().BeEmpty();
    }

    [Fact]
    public void Appears_when_the_startup_check_finishes_after_the_page_rendered()
    {
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"));
        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().NotBeEmpty());
        cut.FindAll(Notice).Should().BeEmpty();

        _signals.Catalog.LastCheck = CatalogChecks.Available();
        _signals.Catalog.Phase = CatalogUpdatePhase.Checked;
        _signals.Catalog.RaiseChanged();

        cut.WaitForAssertion(() => cut.Find(Notice).TextContent.Should().Contain("1 workload and 0 workflows changed"));
    }

    [Fact]
    public void Says_the_update_is_being_applied_rather_than_asking_for_it_while_it_applies()
    {
        // The automatic apply (#36) starts while the user is on this screen; "Review and apply"
        // would ask for something already happening.
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"));
        _signals.Catalog.LastCheck = CatalogChecks.Available();
        _signals.Catalog.Phase = CatalogUpdatePhase.Applying;

        var cut = Render<Welcome>();

        cut.WaitForAssertion(() =>
        {
            var notice = cut.Find(Notice);
            notice.TextContent.Should().Contain("A catalog update is being applied.");
            notice.TextContent.Should().NotContain("Review and apply");
            notice.QuerySelector("a[href='/updates']")!.TextContent.Should().Be("See progress");
        });
    }

    [Fact]
    public void Rebuilds_the_strip_when_an_apply_lands_while_the_page_is_shown()
    {
        // The automatic apply (#36) lands on this screen, the first one after launch. The strip
        // read before it must not stay: a tile for a removed workload would lead nowhere.
        var source = new Mock<IWorkloadSource>();
        source.SetupSequence(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>()))
              .ReturnsAsync([Workload(RepositoryType.ComfyUI, "Krea-2-Turbo")])
              .ReturnsAsync([Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"), Workload(RepositoryType.Fooocus, "Fooocus")]);
        source.SetupGet(s => s.Diagnostics).Returns(Array.Empty<CatalogDiagnostic>());
        var gallery = new GalleryBuilder(source.Object, new WizardModuleRegistry(() => []));
        Services.AddSingleton(source.Object);
        Services.AddSingleton(gallery);
        Services.AddSingleton(new SoftwareGalleryBuilder(gallery));

        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().HaveCount(2));

        // A re-render without new content does not read the catalog again.
        _signals.Catalog.RaiseChanged();
        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().HaveCount(2));

        _signals.Catalog.ContentGeneration = 1;
        _signals.Catalog.RaiseChanged();

        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().HaveCount(3));
        cut.Markup.Should().Contain("Fooocus");
    }

    [Fact]
    public async Task A_read_that_finishes_after_a_newer_one_does_not_replace_it()
    {
        // The page's first read is still running when an apply lands; the second read sees the
        // new content and finishes first. The first must not put the old strip back for good.
        var first = new TaskCompletionSource<IReadOnlyList<InstallationConfiguration>>();
        var source = new Mock<IWorkloadSource>();
        source.SetupSequence(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>()))
              .Returns(first.Task)
              .ReturnsAsync([Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"), Workload(RepositoryType.Fooocus, "Fooocus")]);
        source.SetupGet(s => s.Diagnostics).Returns(Array.Empty<CatalogDiagnostic>());
        var gallery = new GalleryBuilder(source.Object, new WizardModuleRegistry(() => []));
        Services.AddSingleton(source.Object);
        Services.AddSingleton(gallery);
        Services.AddSingleton(new SoftwareGalleryBuilder(gallery));

        var cut = Render<Welcome>();
        _signals.Catalog.ContentGeneration = 1;
        _signals.Catalog.RaiseChanged();
        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().HaveCount(3));

        // The first read ends OnInitializedAsync, which renders once more: wait for that render.
        var renders = cut.RenderCount;
        await cut.InvokeAsync(() => first.SetResult([Workload(RepositoryType.ComfyUI, "Krea-2-Turbo")]));
        cut.WaitForState(() => cut.RenderCount > renders);

        cut.FindAll(".software-card").Should().HaveCount(3);
        cut.Markup.Should().Contain("Fooocus");
    }

    [Fact]
    public async Task A_read_that_fails_after_a_newer_one_does_not_cover_it_with_its_error()
    {
        var first = new TaskCompletionSource<IReadOnlyList<InstallationConfiguration>>();
        var source = new Mock<IWorkloadSource>();
        source.SetupSequence(s => s.GetInstallerWorkloadsAsync(It.IsAny<CancellationToken>()))
              .Returns(first.Task)
              .ReturnsAsync([Workload(RepositoryType.ComfyUI, "Krea-2-Turbo")]);
        source.SetupGet(s => s.Diagnostics).Returns(Array.Empty<CatalogDiagnostic>());
        var gallery = new GalleryBuilder(source.Object, new WizardModuleRegistry(() => []));
        Services.AddSingleton(source.Object);
        Services.AddSingleton(gallery);
        Services.AddSingleton(new SoftwareGalleryBuilder(gallery));

        var cut = Render<Welcome>();
        _signals.Catalog.ContentGeneration = 1;
        _signals.Catalog.RaiseChanged();
        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().HaveCount(2));

        var renders = cut.RenderCount;
        await cut.InvokeAsync(() => first.SetException(new IOException("catalog moved away mid-read")));
        cut.WaitForState(() => cut.RenderCount > renders);

        cut.FindAll(".gallery-error").Should().BeEmpty();
        cut.FindAll(".software-card").Should().HaveCount(2);
    }

    [Fact]
    public async Task Unsubscribes_from_the_coordinator_on_dispose()
    {
        Arrange(Workload(RepositoryType.ComfyUI, "Krea-2-Turbo"));
        var cut = Render<Welcome>();
        cut.WaitForAssertion(() => cut.FindAll(".software-card").Should().NotBeEmpty());
        var before = _signals.Catalog.Subscribers;   // page + its TopBar
        before.Should().Be(2, "the page and its TopBar each subscribe once");

        await DisposeComponentsAsync();

        _signals.Catalog.Subscribers.Should().Be(0, $"{before} handlers were attached and all must go");
    }
}

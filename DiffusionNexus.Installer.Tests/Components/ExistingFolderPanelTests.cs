using Bunit;
using DiffusionNexus.Installer.Core.Existing;
using DiffusionNexus.Installer.Core.Host;
using DiffusionNexus.Installer.Core.Modules;
using DiffusionNexus.Installer.Core.Wizard;
using DiffusionNexus.Installer.Electron.Components.Wizard;
using DiffusionNexus.Installer.SDK.Models.Configuration;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services.Installation.Existing;
using DiffusionNexus.Installer.SDK.Services.Settings;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace DiffusionNexus.Installer.Tests.Components;

/// <summary>
/// The update's folder box (#80): the check starts the install's Python to read its torch, which
/// the SDK gives up to two minutes, and the page has to look busy meanwhile instead of idle.
/// </summary>
public class ExistingFolderPanelTests : BunitContext
{
    private const string Folder = @"E:\AI\ComfyUI";

    private readonly Mock<IExistingComfyUIInspector> _inspector = new();
    private readonly TaskCompletionSource<ExistingComfyUIProfile> _answer = new();

    public ExistingFolderPanelTests()
    {
        Services.AddSingleton(Mock.Of<IFolderPicker>());
        _inspector.Setup(i => i.InspectAsync(Folder, It.IsAny<CancellationToken>())).Returns(_answer.Task);
    }

    private async Task<ExistingFolderModule> ModuleAsync(string? remembered = null)
    {
        var settings = new Mock<IUserSettingsRepository>();
        settings.Setup(s => s.GetOrCreateForCurrentUserAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new UserSettings { LastExistingComfyUIFolder = remembered });
        var workload = new InstallationConfiguration { Name = "A", Repository = new MainRepositorySettings { Type = RepositoryType.ComfyUI } };
        var union = ExtendConfigurationMerger.Union([new WorkloadChoice(workload, 0)]);
        var selection = new WizardSelection { Workload = union.Configuration, Mode = WizardMode.UpdateExisting };
        selection.Existing = new ExistingRun(selection, union, [workload], null);

        var module = new ExistingFolderModule(_inspector.Object, settings.Object) { CheckDelay = TimeSpan.Zero };
        await module.InitializeAsync(selection);
        return module;
    }

    private static ExistingComfyUIProfile Supported() =>
        new(Folder, ExistingInstallSupport.Supported, Folder, Folder + @"\venv", "3.12.9", new InstalledTorchStack("2.11.0", "13.0", false, false),
            ManagerInstalled: true, UpdateScript: UpdateScriptState.Current);

    [Fact]
    public async Task A_folder_being_checked_shows_a_spinner_and_says_what_takes_the_time()
    {
        var module = await ModuleAsync();
        var cut = Render<ExistingFolderPanel>(p => p.Add(x => x.Module, module));
        // There before the note: a live region that arrives holding its text is often not read at all.
        cut.Find("[role=status].folder-status").TextContent.Trim().Should().BeEmpty();

        cut.Find(".path-row input").Input(Folder);

        var working = cut.Find("[role=status] .folder-check");
        working.QuerySelector(".spinner").Should().NotBeNull("a line that does not move looked like a page that had stopped");
        // The SDK gives the probe two minutes: no smaller promise.
        working.TextContent.Should().Contain("Checking your ComfyUI").And.Contain("Python").And.Contain("two minutes");
        // Where the answer will appear, under the box, not above it in hint grey.
        cut.Markup.IndexOf("folder-check", StringComparison.Ordinal)
            .Should().BeGreaterThan(cut.Markup.IndexOf("path-row", StringComparison.Ordinal));
        cut.FindAll(".validation-error").Should().BeEmpty("nothing is wrong yet");
    }

    [Fact]
    public async Task The_remembered_folder_still_being_checked_when_the_page_shows_gets_the_note()
    {
        // Its check starts before the page shows. The note follows the first render, so the status
        // region is in the page before it, and a screen reader reads it.
        var module = await ModuleAsync(remembered: Folder);

        var cut = Render<ExistingFolderPanel>(p => p.Add(x => x.Module, module));

        cut.Find("[role=status] .folder-check .spinner");
    }

    [Fact]
    public async Task The_answer_replaces_the_spinner()
    {
        var module = await ModuleAsync();
        var cut = Render<ExistingFolderPanel>(p => p.Add(x => x.Module, module));
        cut.Find(".path-row input").Input(Folder);
        cut.Find("[role=status] .spinner");

        _answer.SetResult(Supported());

        cut.WaitForAssertion(() =>
        {
            cut.FindAll(".spinner").Should().BeEmpty();
            cut.Find("[data-role=found]").TextContent.Should().Contain("2.11.0 with CUDA 13.0");
        }, TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task Coming_back_keeps_the_summary_while_it_is_checked_again()
    {
        // The answer only changes if the install did, so the summary the user saw stays on screen.
        _answer.SetResult(Supported());
        var again = new TaskCompletionSource<ExistingComfyUIProfile>();
        var module = await ModuleAsync();
        module.Folder = Folder;
        await module.WhenAnswered;
        _inspector.Setup(i => i.InspectAsync(Folder, It.IsAny<CancellationToken>())).Returns(again.Task);
        var cut = Render<ExistingFolderPanel>(p => p.Add(x => x.Module, module));

        await module.RefreshAfterResumeAsync();
        cut.Render();

        cut.Find("[data-role=found]").TextContent.Should().Contain("2.11.0 with CUDA 13.0");
        cut.Find("[role=status] .folder-check").TextContent.Should().Contain("Checking your ComfyUI again");
        // The note is read out, not the whole summary with it; and it sits under the summary, so the summary never moves.
        cut.Find("[role=status]").QuerySelector("[data-role=found]").Should().BeNull();
        cut.Markup.IndexOf("folder-status", StringComparison.Ordinal)
            .Should().BeGreaterThan(cut.Markup.IndexOf("data-role=\"found\"", StringComparison.Ordinal));

        again.SetResult(Supported());
        cut.WaitForAssertion(() => cut.FindAll(".folder-check").Should().BeEmpty(), TimeSpan.FromSeconds(10));
    }
}

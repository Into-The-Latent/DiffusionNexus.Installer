using Bunit;
using DiffusionNexus.Installer.Core.Host;
using DiffusionNexus.Installer.Core.Install;
using DiffusionNexus.Installer.Electron.Components.Pages;
using DiffusionNexus.Installer.Electron.Services;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Installer.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using static DiffusionNexus.Installer.Tests.Support.HistoryEntries;

namespace DiffusionNexus.Installer.Tests.Components;

/// <summary>
/// The History screen (#51): the SDK decides what a row says and what a pill counts; these tests hold the
/// page to showing exactly that, and to never failing over a folder, a log or a clipboard.
/// </summary>
public class HistoryPageTests : BunitContext, IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("dn-history-page-").FullName;
    private readonly RecordingInstallHistory _history = new();
    private readonly Mock<IPostInstallActions> _actions = new();
    private readonly Mock<IClipboard> _clipboard = new();
    private readonly Mock<IInstallSession> _session = new();

    public HistoryPageTests()
    {
        _clipboard.SetupGet(c => c.IsAvailable).Returns(true);
        _clipboard.Setup(c => c.SetTextAsync(It.IsAny<string>())).Returns(Task.CompletedTask);
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Idle);

        Services.AddSingleton<IInstallHistory>(_history);
        Services.AddSingleton(_actions.Object);
        Services.AddSingleton(_clipboard.Object);
        Services.AddSingleton(_session.Object);
        Services.AddSingleton(new InstallRunApp(InstallerApp, "3.0.16"));
        Services.AddSingleton(new ReturnTarget(new StubCatalogUpdateCoordinator()));
    }

    void IDisposable.Dispose()
    {
        try { Directory.Delete(_folder, recursive: true); } catch { /* best-effort */ }
        base.Dispose();
        GC.SuppressFinalize(this);
    }

    private Func<string, bool> _folderExists = Directory.Exists;

    private IRenderedComponent<History> Page(params IEnumerable<InstallRunEntry> entries)
    {
        _history.Entries.AddRange(entries);
        var page = Render<History>(p => p.Add(x => x.FolderExists, f => _folderExists(f)));
        page.WaitForElement("[data-role=history-row], [data-role=history-empty]");
        return page;
    }

    private static string[] RowIds(IRenderedComponent<History> page) =>
        [.. page.FindAll("[data-role=history-row]").Select(r => r.GetAttribute("data-id")!)];

    private static string Text(IRenderedComponent<History> page, string role) => page.Find($"[data-role={role}]").TextContent.Trim();

    private static string AppPill(string app) => $"[data-role=pill-app][data-app='{app}']";

    [Fact]
    public void It_lists_the_runs_it_was_given_in_order()
    {
        var page = Page(Seven());

        RowIds(page).Should().Equal(Enumerable.Range(1, 7).Select(Id));
        page.Find("h1").TextContent.Should().Be("History");
        page.Markup.Should().Contain("Every install, update and model download this PC has run, with its full log.")
            .And.Contain("The newest 50 runs are kept.");
        page.Find("a.back-link").GetAttribute("href").Should().Be("/");
    }

    [Fact]
    public void A_row_says_who_ran_what_where_and_how_it_ended()
    {
        var row = Page(Seven()).FindAll("[data-role=history-row]")[0];

        row.TextContent.Should().Contain("ComfyUI - Krea 2 Turbo").And.Contain("Install").And.Contain(@"Q:\nope")
            .And.Contain("8 Mar 2025").And.Contain("took 11 min");
        var tag = row.QuerySelector("[data-role=row-app]")!;
        tag.TextContent.Should().Be(InstallerApp);
        tag.ClassList.Should().NotContain("history-app-other");
        var badge = row.QuerySelector("[data-role=row-badge]")!;
        badge.TextContent.Should().Be("Installation complete");
        badge.ClassList.Should().Contain("history-badge-ok");
        row.QuerySelector("[data-role=row-message]")!.TextContent.Should().Be("The run's message.");
        row.QuerySelector("[data-role=row-view]")!.GetAttribute("href").Should().Be($"/history/{Id(1)}");
    }

    [Theory]
    [InlineData(InstallRunStatus.Completed, "history-badge-ok")]
    [InlineData(InstallRunStatus.Failed, "history-badge-bad")]
    [InlineData(InstallRunStatus.CompletedWithProblems, "history-badge-warn")]
    [InlineData(InstallRunStatus.Cancelled, "history-badge-muted")]
    [InlineData(InstallRunStatus.Running, "history-badge-muted")]
    [InlineData(InstallRunStatus.DidNotFinish, "history-badge-muted")]
    public void The_badge_has_the_colour_of_its_status(InstallRunStatus status, string expected)
    {
        var page = Page(Entry(Id(1), InstallerApp, status, _folder));

        page.Find("[data-role=row-badge]").ClassList.Should().Contain(expected);
    }

    [Fact]
    public void Another_apps_run_is_tagged_as_such()
    {
        var page = Page(Seven());

        page.Find($"[data-id='{Id(7)}'] [data-role=row-app]").ClassList.Should().Contain("history-app-other");
    }

    [Fact]
    public void The_pills_show_the_numbers_of_their_rows()
    {
        var page = Page(Seven());

        Text(page, "pill-all").Should().Be("All 7");
        Text(page, "pill-problems").Should().Be("Problems 3");
        Text(page, "pill-all-apps").Should().Be("All apps 7");
        page.Find(AppPill(InstallerApp)).TextContent.Trim().Should().Be("Easy Workload Installer 6");
        page.Find(AppPill(StudioApp)).TextContent.Trim().Should().Be("DiffusionNexus Studio 1");
        page.FindAll(".on").Select(p => p.GetAttribute("data-role")).Should().Equal("pill-all", "pill-all-apps");
    }

    [Fact]
    public async Task The_two_filter_groups_combine()
    {
        var page = Page(Seven());

        await page.Find("[data-role=pill-problems]").ClickAsync();
        RowIds(page).Should().Equal(Id(2), Id(3), Id(6));
        page.Find(AppPill(StudioApp)).TextContent.Trim().Should().Be("DiffusionNexus Studio 0");

        await page.Find(AppPill(StudioApp)).ClickAsync();
        RowIds(page).Should().BeEmpty();
        Text(page, "history-empty").Should().Be("No runs match these filters.");

        await page.Find("[data-role=pill-all]").ClickAsync();
        RowIds(page).Should().Equal(Id(7));
        Text(page, "pill-all").Should().Be("All 1");
        page.Find(AppPill(StudioApp)).ClassList.Should().Contain("on");
    }

    [Fact]
    public void With_runs_from_one_app_there_are_no_app_pills()
    {
        var page = Page(Seven().Take(6));

        page.FindAll("[data-role=pill-all-apps], [data-role=pill-app]").Should().BeEmpty();
    }

    [Fact]
    public void An_empty_history_says_so()
    {
        var page = Page();

        Text(page, "history-empty").Should().Be("Nothing has been run yet.");
        Text(page, "pill-all").Should().Be("All 0");
    }

    [Fact]
    public void A_folder_that_does_not_exist_disables_open_folder_and_says_why()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Failed, Path.Combine(_folder, "gone")));

        page.WaitForAssertion(() => Text(page, "row-reason").Should().Be("This folder does not exist."));
        page.Find("[data-role=row-open-folder]").HasAttribute("disabled").Should().BeTrue();
    }

    [Fact]
    public async Task An_existing_folder_opens()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));

        page.FindAll("[data-role=row-reason]").Should().BeEmpty();
        await page.Find("[data-role=row-open-folder]").ClickAsync();

        page.WaitForAssertion(() => _actions.Verify(a => a.OpenFolder(_folder), Times.Once));
    }

    // Windows takes about 21 seconds to give up on a computer that is off (#60). Asked while rendering, that
    // froze the whole app; the other rows, and the folders on other drives, must not wait for it.
    [Fact]
    public async Task A_folder_on_a_computer_that_is_off_holds_nothing_up()
    {
        using var gate = new ManualResetEventSlim();
        _folderExists = folder =>
        {
            if (folder.StartsWith(@"\\nas", StringComparison.Ordinal)) gate.Wait(TimeSpan.FromSeconds(30));
            return false;
        };

        var page = Page(
            Entry(Id(1), InstallerApp, InstallRunStatus.Completed, @"\\nas\ai\ComfyUI"),
            Entry(Id(2), InstallerApp, InstallRunStatus.Completed, @"Q:\gone"));

        page.WaitForAssertion(() => page.Find($"[data-id='{Id(2)}'] [data-role=row-reason]").TextContent.Should().Be("This folder does not exist."));
        page.FindAll($"[data-id='{Id(1)}'] [data-role=row-reason]").Should().BeEmpty("it has not answered, which is not a no");
        await page.Find("[data-role=pill-problems]").ClickAsync();
        page.FindAll("[data-role=history-row]").Should().BeEmpty("the pills work while the folder is asked");
        await page.Find("[data-role=pill-all]").ClickAsync();

        gate.Set();

        page.WaitForAssertion(() => page.Find($"[data-id='{Id(1)}'] [data-role=row-reason]").TextContent.Should().Be("This folder does not exist."));
    }

    // Explorer opens Documents for a folder that is not there, so the click asks once more.
    [Fact]
    public async Task A_folder_deleted_while_the_list_is_open_is_not_opened()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));
        page.FindAll("[data-role=row-reason]").Should().BeEmpty();
        Directory.Delete(_folder);

        await page.Find("[data-role=row-open-folder]").ClickAsync();

        page.WaitForAssertion(() => Text(page, "row-reason").Should().Be("This folder does not exist."));
        page.Find("[data-role=row-open-folder]").HasAttribute("disabled").Should().BeTrue();
        page.FindAll(".validation-error").Should().BeEmpty();
        _actions.Verify(a => a.OpenFolder(It.IsAny<string>()), Times.Never);
    }

    /// <summary>The list gets its answers at once; from then on the folder takes until the gate opens.</summary>
    private IRenderedComponent<History> PageWithFoldersThatGoSlow(ManualResetEventSlim gate, params IEnumerable<InstallRunEntry> entries)
    {
        var page = Page(entries);
        _folderExists = _ => { gate.Wait(TimeSpan.FromSeconds(30)); return true; };
        return page;
    }

    // A disk that has to wake up: nothing on screen used to change, and every further click opened a window.
    [Fact]
    public async Task A_folder_slow_to_answer_says_so_and_opens_once()
    {
        using var gate = new ManualResetEventSlim();
        var page = PageWithFoldersThatGoSlow(gate, Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));

        var first = page.Find("[data-role=row-open-folder]").ClickAsync();
        var second = page.Find("[data-role=row-open-folder]").ClickAsync();
        page.WaitForAssertion(() => Text(page, "row-reason").Should().Be("Looking for the folder..."));
        page.Find("[data-role=row-open-folder]").HasAttribute("disabled").Should().BeTrue();
        gate.Set();
        await Task.WhenAll(first, second);

        _actions.Verify(a => a.OpenFolder(_folder), Times.Once);
        page.WaitForAssertion(() => page.FindAll("[data-role=row-reason]").Should().BeEmpty());
        page.Find("[data-role=row-open-folder]").HasAttribute("disabled").Should().BeFalse();
    }

    [Fact]
    public async Task A_folder_that_answers_after_the_page_was_left_is_not_opened()
    {
        using var gate = new ManualResetEventSlim();
        var page = PageWithFoldersThatGoSlow(gate, Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));

        var click = page.Find("[data-role=row-open-folder]").ClickAsync();
        // On the dispatcher: called while it is busy, bUnit empties its list first and disposes nothing.
        await page.InvokeAsync(() => DisposeComponentsAsync());
        gate.Set();
        await click;

        _actions.Verify(a => a.OpenFolder(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public async Task A_folder_that_opens_late_leaves_another_rows_error_alone()
    {
        using var gate = new ManualResetEventSlim();
        var page = PageWithFoldersThatGoSlow(gate,
            Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder), Entry(Id(2), InstallerApp, InstallRunStatus.Completed, _folder));

        var click = page.Find($"[data-id='{Id(1)}'] [data-role=row-open-folder]").ClickAsync();
        await page.Find($"[data-id='{Id(2)}'] [data-role=row-open-log]").ClickAsync();
        gate.Set();
        await click;

        page.Find($"[data-id='{Id(2)}'] .validation-error").TextContent.Should().Be("No log was saved for this run.");
    }

    [Fact]
    public void A_run_without_a_log_disables_both_log_buttons()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder, hasLog: false));

        page.Find("[data-role=row-open-log]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-role=row-copy-log]").HasAttribute("disabled").Should().BeTrue();
        Text(page, "row-reason").Should().Be("No log was saved for this run.");
    }

    [Fact]
    public async Task Open_log_opens_the_saved_file()
    {
        _history.Logs[Id(1)] = "the log";
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));

        await page.Find("[data-role=row-open-log]").ClickAsync();

        _actions.Verify(a => a.OpenFile($@"X:\history\{Id(1)}.log.txt"), Times.Once);
    }

    [Fact]
    public async Task Copy_log_copies_the_saved_text_and_says_copied()
    {
        _history.Logs[Id(1)] = "the log";
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));
        page.Markup.Should().NotContain("Copied");

        await page.Find("[data-role=row-copy-log]").ClickAsync();

        _clipboard.Verify(c => c.SetTextAsync("the log"), Times.Once);
        page.Markup.Should().Contain("Copied");
    }

    // The list was read a while ago; the other app's run may have pruned this one since.
    [Theory]
    [InlineData("row-open-log")]
    [InlineData("row-copy-log")]
    public async Task A_log_that_is_gone_by_the_time_of_the_click_is_a_message(string button)
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));

        await page.Find($"[data-role={button}]").ClickAsync();

        page.Find(".validation-error").TextContent.Should().Be("No log was saved for this run.");
        _actions.Verify(a => a.OpenFile(It.IsAny<string>()), Times.Never);
        _clipboard.Verify(c => c.SetTextAsync(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void Without_a_clipboard_there_is_no_copy_button()
    {
        _clipboard.SetupGet(c => c.IsAvailable).Returns(false);

        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));

        page.FindAll("[data-role=row-copy-log]").Should().BeEmpty();
        page.FindAll("[data-role=row-open-log]").Should().ContainSingle();
    }

    [Fact]
    public async Task A_failed_action_is_a_message_in_its_row_not_a_crash()
    {
        _history.Logs[Id(2)] = "the log";
        _actions.Setup(a => a.OpenFile(It.IsAny<string>())).Throws(new InvalidOperationException("no viewer"));
        var page = Page(Seven(_folder));

        await page.Find($"[data-id='{Id(2)}'] [data-role=row-open-log]").ClickAsync();

        page.FindAll(".validation-error").Should().ContainSingle();
        page.Find($"[data-id='{Id(2)}'] .validation-error").TextContent.Should().Be("Could not open the log: no viewer");
        RowIds(page).Should().HaveCount(7);

        // The next action's outcome replaces it: an old error must not sit beside a button that worked.
        await page.Find($"[data-id='{Id(1)}'] [data-role=row-open-folder]").ClickAsync();
        page.WaitForAssertion(() => page.FindAll(".validation-error").Should().BeEmpty());
    }

    [Fact]
    public async Task A_folder_that_cannot_be_opened_is_a_message_too()
    {
        _actions.Setup(a => a.OpenFolder(It.IsAny<string>())).Throws(new InvalidOperationException("blocked"));
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder));

        await page.Find("[data-role=row-open-folder]").ClickAsync();

        page.WaitForAssertion(() => page.Find(".validation-error").TextContent.Should().Be("Could not open the folder: blocked"));
    }

    [Fact]
    public void A_run_still_going_in_another_app_renders()
    {
        var page = Page(
            Entry(Id(1), "Some Future App", InstallRunStatus.Running, _folder),
            Entry(Id(2), InstallerApp, InstallRunStatus.Completed, _folder));

        var row = page.Find($"[data-id='{Id(1)}']");
        row.QuerySelector("[data-role=row-badge]")!.TextContent.Should().Be("Running");
        row.QuerySelector("[data-role=row-message]")!.TextContent.Should().StartWith("Started ").And.EndWith("in Some Future App.");
        page.Find(AppPill("Some Future App")).TextContent.Trim().Should().Be("Some Future App 1");
    }

    [Fact]
    public void A_run_ending_while_the_page_is_open_reloads_the_list()
    {
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Running, _folder));
        _history.Entries[0] = Entry(Id(1), InstallerApp, InstallRunStatus.Completed, _folder);

        // Raised about ten times a second while a run goes: none of those may read the disk again.
        _session.Raise(s => s.Changed += null);
        page.Find("[data-role=row-badge]").TextContent.Should().Be("Running");

        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
        _session.Raise(s => s.Changed += null);

        page.WaitForAssertion(() => page.Find("[data-role=row-badge]").TextContent.Should().Be("Installation complete"));
    }

    // A chosen app whose last run was pruned: the SDK answers with "All apps", and the page must follow it.
    [Fact]
    public async Task A_chosen_app_that_left_the_history_falls_back_to_all_apps()
    {
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Running);
        var page = Page([.. Seven(), Entry(Id(8), "Third App", InstallRunStatus.Completed, _folder)]);
        await page.Find(AppPill(StudioApp)).ClickAsync();
        RowIds(page).Should().Equal(Id(7));

        _history.Entries.RemoveAll(e => e.Record.App.Name == StudioApp);
        _session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
        _session.Raise(s => s.Changed += null);

        page.WaitForAssertion(() => RowIds(page).Should().HaveCount(7));
        page.Find("[data-role=pill-all-apps]").ClassList.Should().Contain("on");
    }

    [Fact]
    public async Task Leaving_the_page_unsubscribes_it()
    {
        var page = Page(Seven());

        await page.InvokeAsync(() => DisposeComponentsAsync());

        _session.VerifyAdd(s => s.Changed += It.IsAny<Action>(), Times.Once);
        _session.VerifyRemove(s => s.Changed -= It.IsAny<Action>(), Times.Once);
    }
}

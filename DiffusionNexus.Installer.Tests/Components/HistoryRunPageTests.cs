using Bunit;
using DiffusionNexus.Installer.Core.Host;
using DiffusionNexus.Installer.Electron.Components.Pages;
using DiffusionNexus.Installer.SDK.Models.History;
using DiffusionNexus.Installer.SDK.Models.Installation;
using DiffusionNexus.Installer.SDK.Services.History;
using DiffusionNexus.Installer.Tests.Support;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;
using static DiffusionNexus.Installer.Tests.Support.HistoryEntries;

namespace DiffusionNexus.Installer.Tests.Components;

/// <summary>One recorded run on a page of its own (#51): its facts, the end of its log, its report.</summary>
public class HistoryRunPageTests : BunitContext
{
    private const string MissingFolder = @"Q:\nope";

    private readonly RecordingInstallHistory _history = new();
    private readonly Mock<IPostInstallActions> _actions = new();
    private readonly Mock<IClipboard> _clipboard = new();

    public HistoryRunPageTests()
    {
        _clipboard.SetupGet(c => c.IsAvailable).Returns(true);
        _clipboard.Setup(c => c.SetTextAsync(It.IsAny<string>())).Returns(Task.CompletedTask);

        Services.AddSingleton<IInstallHistory>(_history);
        Services.AddSingleton(_actions.Object);
        Services.AddSingleton(_clipboard.Object);
    }

    private Func<string, bool> _folderExists = Directory.Exists;

    private IRenderedComponent<HistoryRun> Page(string id)
    {
        var page = Render<HistoryRun>(p => p.Add(x => x.Id, id).Add(x => x.FolderExists, f => _folderExists(f)));
        page.WaitForElement("[data-role=run-heading], [data-role=run-missing]");
        return page;
    }

    private IRenderedComponent<HistoryRun> Page(InstallRunEntry entry, string? log = null)
    {
        _history.Entries.Add(entry);
        if (log is not null) _history.Logs[entry.Record.Id] = log;
        return Page(entry.Record.Id);
    }

    private static string Text(IRenderedComponent<HistoryRun> page, string role) => page.Find($"[data-role={role}]").TextContent.Trim();

    private static InstallReportEntry Row(string operation, InstallReportOutcome outcome, string comment, bool warning = false) => new()
    {
        PlannedOperation = operation, Category = InstallReportCategory.Step, Outcome = outcome, Comment = comment, IsWarning = warning,
    };

    [Fact]
    public void It_shows_the_run_its_facts_its_log_and_its_report()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Failed, MissingFolder,
            message: "could not download Python", catalog: "Catalog v8 (Stable, 51e1684)",
            report: [Row("Git", InstallReportOutcome.Skipped, "already there", warning: true), Row("Python 3.12", InstallReportOutcome.Failed, "timed out")]),
            "first\r\nsecond\r\nthird\r\n");

        Text(page, "run-heading").Should().Be("Installation failed");
        page.Find("[data-role=run-heading]").ClassList.Should().Contain("result-bad");
        Text(page, "run-summary").Should().Contain("ComfyUI - Krea 2 Turbo").And.Contain("Install")
            .And.Contain("8 Mar 2025").And.Contain("took 11 min");
        page.WaitForAssertion(() => Text(page, "run-facts").Should().Contain(@"Q:\nope (does not exist)"));
        Text(page, "run-facts").Should().Contain("could not download Python")
            .And.Contain("Catalog v8 (Stable, 51e1684)").And.Contain("Easy Workload Installer 3.0.16");
        page.Find("[data-role=run-log]").TextContent.Should().Be("first\nsecond\nthird");
        page.FindAll("[data-role=run-log-note]").Should().BeEmpty();
        var rows = page.FindAll("[data-role=run-report] tbody tr");
        rows.Should().HaveCount(2);
        rows[0].ClassList.Should().Contain("report-warning");
        rows[1].TextContent.Should().Contain("Python 3.12").And.Contain("Failed").And.Contain("timed out");
        rows[1].ClassList.Should().NotContain("report-warning");
        page.FindAll("[data-role=run-report-hint], [data-role=run-missing]").Should().BeEmpty();
    }

    [Theory]
    [InlineData(InstallRunStatus.Completed, "result-ok")]
    [InlineData(InstallRunStatus.CompletedWithProblems, "result-bad")]
    [InlineData(InstallRunStatus.Failed, "result-bad")]
    [InlineData(InstallRunStatus.Cancelled, "result-bad")]
    [InlineData(InstallRunStatus.DidNotFinish, "result-bad")]
    [InlineData(InstallRunStatus.Running, null)]
    public void The_heading_has_the_install_screens_colours(InstallRunStatus status, string? expected)
    {
        var page = Page(Entry(Id(1), InstallerApp, status, MissingFolder), "line");

        page.Find("[data-role=run-heading]").ClassList.Should().BeEquivalentTo(expected is null ? Array.Empty<string>() : [expected]);
    }

    // As on the list: a computer that is off takes Windows about 21 seconds (#60).
    [Fact]
    public void A_folder_on_a_computer_that_is_off_does_not_hold_the_page_up()
    {
        using var gate = new ManualResetEventSlim();
        _folderExists = _ => { gate.Wait(TimeSpan.FromSeconds(30)); return false; };

        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, @"\\nas\ai\ComfyUI"), "line");

        Text(page, "run-facts").Should().Contain(@"\\nas\ai\ComfyUI").And.NotContain("does not exist");
        gate.Set();
        page.WaitForAssertion(() => Text(page, "run-facts").Should().Contain("(does not exist)"));
    }

    [Fact]
    public void A_folder_that_exists_is_not_marked_and_a_run_without_a_catalog_names_none()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, Path.GetTempPath()), "line");

        Text(page, "run-facts").Should().NotContain("does not exist").And.NotContain("Catalog");
    }

    [Fact]
    public void A_long_log_shows_its_last_thousand_lines_and_says_so()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, MissingFolder),
            string.Join("\r\n", Enumerable.Range(1, 12345).Select(n => $"line {n}")) + "\r\n");

        var shown = page.Find("[data-role=run-log]").TextContent.Split('\n');
        shown.Should().HaveCount(1000);
        shown[0].Should().Be("line 11346");
        shown[^1].Should().Be("line 12345");
        Text(page, "run-log-note").Should().Be("Showing the last 1,000 of 12,345 lines. Open log shows all.");
    }

    [Fact]
    public void A_log_of_exactly_a_thousand_lines_is_shown_whole()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, MissingFolder),
            string.Join("\r\n", Enumerable.Range(1, 1000).Select(n => $"line {n}")) + "\r\n");

        page.Find("[data-role=run-log]").TextContent.Should().StartWith("line 1\n").And.EndWith("line 1000");
        page.FindAll("[data-role=run-log-note]").Should().BeEmpty();
    }

    [Theory]
    [InlineData(InstallRunStatus.DidNotFinish, "Did not finish")]
    [InlineData(InstallRunStatus.Running, "Running")]
    public void A_run_without_an_end_explains_its_empty_report(InstallRunStatus status, string heading)
    {
        var page = Page(Entry(Id(1), InstallerApp, status, MissingFolder), "one line");

        Text(page, "run-heading").Should().Be(heading);
        Text(page, "run-report-hint").Should().Be("The report is saved when a run ends.");
        page.FindAll("[data-role=run-report]").Should().BeEmpty();
        Text(page, "run-log").Should().Be("one line");
    }

    // HasLog false: no file when the record was read. HasLog true with no text: gone, or not readable, since.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_run_without_a_log_says_so(bool hadOne)
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, MissingFolder, hasLog: hadOne));

        page.Markup.Should().Contain("No log was saved for this run.");
        page.FindAll("[data-role=run-log]").Should().BeEmpty();
        page.Find("[data-role=run-open-log]").HasAttribute("disabled").Should().BeTrue();
        page.Find("[data-role=run-copy-log]").HasAttribute("disabled").Should().BeTrue();
    }

    [Theory]
    [InlineData("20250101-000000Z-ffffffff")]
    [InlineData(@"..\x")]
    [InlineData("not-an-id")]
    public void An_id_that_is_no_run_says_the_run_is_gone(string id)
    {
        var page = Page(id);

        Text(page, "run-missing").Should().Be("This run is no longer in the history.");
        page.Find("a[data-role=run-back]").GetAttribute("href").Should().Be("/history");
        page.FindAll("[data-role=run-heading]").Should().BeEmpty();
    }

    [Fact]
    public async Task Open_log_and_copy_log_act_on_the_saved_file()
    {
        var log = string.Join("\r\n", Enumerable.Range(1, 1500).Select(n => $"line {n}"));
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, MissingFolder), log);

        await page.Find("[data-role=run-open-log]").ClickAsync();
        await page.Find("[data-role=run-copy-log]").ClickAsync();

        _actions.Verify(a => a.OpenFile($@"X:\history\{Id(1)}.log.txt"), Times.Once);
        _clipboard.Verify(c => c.SetTextAsync(log), Times.Once, "the whole log, not the lines on screen");
        // Left of the buttons, which stand at the right edge: after them it would move both under the cursor.
        page.Find(".panel-head-actions").Children.Select(c => c.TextContent).Should().Equal("Copied", "Open log", "Copy log");
    }

    [Fact]
    public async Task A_failed_action_is_a_message_not_a_crash()
    {
        _actions.Setup(a => a.OpenFile(It.IsAny<string>())).Throws(new InvalidOperationException("no viewer"));
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, MissingFolder), "line");

        await page.Find("[data-role=run-open-log]").ClickAsync();

        page.Find(".validation-error").TextContent.Should().Be("Could not open the log: no viewer");
        page.FindAll("[data-role=run-log]").Should().ContainSingle();
    }

    [Fact]
    public void The_way_back_leads_to_the_history()
    {
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, MissingFolder), "line");

        page.Find("a[data-role=run-back]").GetAttribute("href").Should().Be("/history");
        Text(page, "run-back").Should().Be("← Back to History");
    }

    [Fact]
    public void A_changed_id_loads_the_other_run()
    {
        _history.Entries.Add(Entry(Id(2), InstallerApp, InstallRunStatus.Cancelled, MissingFolder));
        _history.Logs[Id(2)] = "the other log";
        var page = Page(Entry(Id(1), InstallerApp, InstallRunStatus.Completed, MissingFolder), "line");

        page.Render(p => p.Add(x => x.Id, Id(2)));

        page.WaitForAssertion(() => Text(page, "run-heading").Should().Be("Cancelled"));
        Text(page, "run-log").Should().Be("the other log");
    }
}

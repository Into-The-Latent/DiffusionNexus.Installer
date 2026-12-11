# Install History (Installer) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every run of the Easy Workload Installer is recorded in the shared install history, and the installer shows the history on a screen of its own with a page per run.

**Architecture:** The storage, the status of a run, the headline, the row texts and the filter numbers come from the SDK (2.7.0, namespace `DiffusionNexus.Installer.SDK.Services.History`). `InstallSession` hands each run to `IInstallHistory`: begin, every log line, end. Two new Blazor pages (`/history`, `/history/{Id}`) render what the SDK returns; they hold markup and click handlers only.

**Tech Stack:** .NET 10, Blazor Server in Electron.NET, bUnit 2.8, xUnit, Moq, FluentAssertions 7.2.2.

**Spec:** `docs/superpowers/specs/2026-12-11-install-history-design.md` (this repo). Sections 5, 7.2, 7.3 and 9 are this plan's. The mock-up is `docs/superpowers/specs/assets/2026-12-11-install-history/mockups/install-history-v3.html`; where it differs from the spec, the spec wins (spec section 11). Read the spec before starting.

**Repo and branch:** `E:\Repos\DiffusionNexus.Installer`, branch `feature/51-install-history` (exists, from `main`). Issue #51. One PR into `main`. GitHub account: `gh auth switch --user Into-The-Latent` before every push or PR (another session may have switched it; a 403 on push means the wrong account is active).

**Precondition:** SDK 2.7.0 is published (SDK issue #108, plan `E:\Repos\DiffusionNexus.Installer.SDK\docs\superpowers\plans\2026-12-11-install-history-sdk.md`). If `dotnet restore` cannot find `DiffusionNexus.Installer.SDK.Services` 2.7.0, stop and report; do not build against the local SDK checkout instead, because the branch's CI runs on every push and uses the packages.

## Global Constraints

- Builds use the published packages: plain `dotnet build DiffusionNexus.Installer.slnx` (the tracked `Directory.Build.props` sets `UseLocalSDK=false`). Never pass `-p:UseLocalSDK=true` in this plan.
- After every task: `dotnet build DiffusionNexus.Installer.slnx` with no new warnings, then the task's tests. Commit and push after every task.
- Nothing about the history may change how a run ends. In `InstallSession.StartAsync`'s `finally`, every history call is inside its own `try`/`catch (Exception)`; `Phase = ended` and `NotifyNow()` stay in their own `finally` as today.
- No storage code, no status rule, no headline, no count and no duration text in this repo. If a page needs a text or a number about a run, it comes from `InstallRunText`, `InstallRunHeadline` or `InstallHistoryView`.
- The existing log file in the install folder keeps its place, name and text. `InstallLogFileTests` pass unchanged.
- The result headings of the install screen do not change by a word. The heading tests in `Components/InstallStageTests.cs` and `Components/UpdateConfirmTests.cs` pass unchanged.
- No test writes into the real `%LocalAppData%`. A test that needs a real store sets `InstallHistoryOptions.Folder` to a temporary folder. The history's registration stays in `Program.cs` and does not move into `AddInstallerHostServices` (the DI test builds from that method and runs a real session).
- Exact copy (from the spec): "History"; "Every install, update and model download this PC has run, with its full log."; "The newest 50 runs are kept."; "Nothing has been run yet."; "No runs match these filters."; "This folder does not exist."; "No log was saved for this run."; "This run is no longer in the history."; "The report is saved when a run ends."; "Showing the last 1,000 of N lines. Open log shows all." (N with thousands separators, invariant culture); "This run is in History."
- `app.css` has no compiler: after editing it, run the stylesheet tests, which catch an unbalanced brace.
- On-screen checks run on the BenQ monitor only (hardware ID `BNQ7F05`, the non-primary 16:9 screen left of 0). Select the test build by its exe path, never by process name, and capture the window, not the screen. If the BenQ is not connected, ask the owner.
- Tool rules on this PC: Read tool before Edit or Write on an existing file; a script over 6,000 characters or with a double backslash goes into a file first; never Read a file in the same step that creates it.

## Review Focus

Things the spec implies that a user will meet; each has a test in the task named.

1. A run that fails before the session reached the orchestrator (an exception while the options are built): still recorded, with the lines buffered so far. Task 1.
2. A history whose methods throw (a bug in a future SDK): the run still ends, the screen still leaves "Installing". Task 1.
3. A record made by another app with an unknown name, and a run that is still running in that app: the row renders, the app pills appear, View works. Task 3.
4. A run whose folder was deleted after it was listed: Open folder is disabled with its reason, never an error banner. Task 3.
5. An id in the address that is not a run (`/history/..%5Cx`, an old link after the run was pruned): the page says the run is no longer in the history. Task 4.

## File Structure

```
DiffusionNexus.Installer.Core/
  DiffusionNexus.Installer.Core.csproj            SDK packages 2.6.1 -> 2.7.0
  Install/InstallRunKinds.cs                      new: WizardSelection -> InstallRunKind
  Install/InstallSession.cs                       records the run
  Install/IInstallSession.cs                      HistoryRunId
  Install/InstallLogFile.cs                       line format from the SDK
  Host/IPostInstallActions.cs                     OpenFile
  CoreServiceCollectionExtensions.cs              the session gets the history and the app
DiffusionNexus.Installer.Electron/
  DiffusionNexus.Installer.Electron.csproj        SDK packages 2.6.1 -> 2.7.0
  Program.cs                                      registers the history and the app identity
  Services/ElectronPostInstallActions.cs          OpenFile
  Components/Shared/TopBar.razor                  History link
  Components/Wizard/InstallStage.razor            headline from the SDK, History hint
  Components/Pages/History.razor                  new: /history
  Components/Pages/HistoryRun.razor               new: /history/{Id}
  wwwroot/app.css                                 history styles
DiffusionNexus.Installer.Tests/
  Support/RecordingInstallHistory.cs              new: a hand-written IInstallHistory for session and page tests
  Install/InstallRunKindsTests.cs, Install/InstallSessionHistoryTests.cs      new
  Components/HistoryPageTests.cs, Components/HistoryRunPageTests.cs           new
docs/manual-smoke.md                              section 13
```

---

### Task 1: The session records every run

**Files:**
- Modify: `DiffusionNexus.Installer.Core/DiffusionNexus.Installer.Core.csproj` and `DiffusionNexus.Installer.Electron/DiffusionNexus.Installer.Electron.csproj` (the eight `2.6.1` SDK references → `2.7.0`)
- Create: `DiffusionNexus.Installer.Core/Install/InstallRunKinds.cs`
- Modify: `DiffusionNexus.Installer.Core/Install/InstallSession.cs`, `IInstallSession.cs`, `InstallLogFile.cs`, `DiffusionNexus.Installer.Core/CoreServiceCollectionExtensions.cs`
- Test: `DiffusionNexus.Installer.Tests/Support/RecordingInstallHistory.cs`, `Install/InstallRunKindsTests.cs`, `Install/InstallSessionHistoryTests.cs`

**Interfaces:**
- Consumes (SDK 2.7.0): `IInstallHistory.Begin(InstallRunStart) : IInstallRun`; `IInstallRun.Id`, `.AppendLog(DateTimeOffset, LogLevel, string)`, `.Complete(InstallRunEnd)`; `InstallRunApp(string Name, string Version)`; `InstallRunHeadline.For(InstallRunKind, InstallationResult, IReadOnlyList<InstallReportEntry>) : InstallRunVerdict(Headline, Outcome)`; `InstallLogText.Line(DateTimeOffset, LogLevel, string)`.
- Produces:

```csharp
// Install/InstallRunKinds.cs
public static class InstallRunKinds
{
    public static InstallRunKind From(WizardSelection selection);
    // FreshInstall -> Install; ModelsOnly -> ModelDownload; UpdateExisting with UpdateOnly -> Update; UpdateExisting without -> Extend
}

// InstallSession
public InstallSession(IInstallationOrchestrator orchestrator, TimeSpan? flushInterval = null,
    ICatalogProvenance? catalog = null, IInstallHistory? history = null, InstallRunApp? app = null);

// IInstallSession
/// The id of the history record of the current or most recent run; null before any run and when it was not recorded.
string? HistoryRunId { get; }
```

`RecordingInstallHistory` (test support, `IInstallHistory`): `List<RecordedRun> Runs`, where `RecordedRun : IInstallRun` exposes `Start`, `List<(LogLevel Level, string Message)> Lines`, `InstallRunEnd? End`, `int CompleteCalls`, and `Id` (a fixed valid id such as `20261211-130502Z-00000001`, counting up). `bool ThrowEverywhere` makes `Begin`, `AppendLog` and `Complete` throw `InvalidOperationException`. The four read members return what a test puts into `List<InstallRunEntry> Entries` and `Dictionary<string, string> Logs`; `LogPath(id)` returns `Logs` has the id ? `@"X:\history\" + id + ".log.txt"` : null.

How the session changes (read `InstallSession.StartAsync` first; the order matters):

1. History is on only when both `history` and `app` were given.
2. At the state reset at the top of `StartAsync`, `HistoryRunId` becomes null.
3. Inside the `try`, after the two token sources are created: build the options (`plan.ToOptions() with { OnReportRow = OnReportRow }`, moved up from where it is today, because that call is what writes the chosen folder into the selection for some modules), then take the catalog reading, then begin the record, then append the catalog line and the model check notes as today. `RecordCatalog` is split so the reading is taken before the record begins and the line is appended after: the record's `Catalog` is the reading's `Text`, or null when there is none.
4. The `InstallRunStart`: `App` = the app; `Kind` = `InstallRunKinds.From(plan.Selection)`; `WorkloadName` = `plan.Selection.Workload.Name`; `WorkloadId` = `plan.Selection.Workload.Id` only when the run is a fresh install or a models-only download of a single workload (`!plan.Selection.IsMultiple` and mode is not `UpdateExisting`), else null; `SoftwareType` = `plan.Selection.Workload.Repository.Type.ToString()`; `TargetFolder` = `plan.Selection.TargetFolder`; `StartedAt` = `DateTimeOffset.Now`.
5. `Append`, after it has enqueued the line under the lock, hands the line to the current run outside the lock.
6. In the outer `finally`, after `WriteLogFile(plan, ended)` and before the inner `finally` that sets the phase: if no record was begun (an exception came before step 3 reached it), begin one now and replay the buffered lines (`SnapshotLog()`) into it. Then complete: verdict = `InstallRunHeadline.For(kind, Result ?? InstallationResult.Failure(ended.ToString()), ReportRows)`; `Message` = the result's message; `OutcomeText` = the same string `WriteLogFile` computes for the file's "Outcome:" line (compute it once and share it); `EndedAt` = `DateTimeOffset.Now`; `RepositoryPath` = the result's; `Report` = `ReportRows`.
7. Every call into the history in steps 3, 5 and 6 is wrapped in `try`/`catch (Exception)` and ignored on failure; after a throw from `AppendLog`, the session stops handing lines to that run.

`InstallLogFile.AppendLines` builds each line with `InstallLogText.Line(line.Timestamp, line.Level, line.Message)`.

`AddInstallerCore`: the session factory passes `history: sp.GetService<IInstallHistory>()` and `app: sp.GetService<InstallRunApp>()`.

- [ ] **Step 1: Pin the SDK.** Change the eight references, run `dotnet build DiffusionNexus.Installer.slnx`. Expected: restore finds 2.7.0, build green. If restore fails, stop and report (precondition).

- [ ] **Step 2: Write the failing tests.** Reuse `PlanAsync(mode)` and the orchestrator mock setup from `Install/InstallSessionTests.cs` (copy the helper; the file's tests are the pattern). `App` is `new InstallRunApp("Easy Workload Installer", "3.0.16")`.

`InstallRunKindsTests`: one `[Theory]` with the four mappings above.

`InstallSessionHistoryTests`:

```csharp
[Fact]
public async Task A_successful_run_is_begun_logged_and_completed_once()
{
    // orchestrator logs "Cloning" through the IProgress<InstallLogEntry> it is handed, adds one report row, returns Success("done", repoPath: @"C:\Installs\Fooocus\Fooocus")
    var history = new RecordingInstallHistory();
    var session = new InstallSession(orchestrator.Object, history: history, app: App);
    await session.StartAsync(plan);

    var run = history.Runs.Should().ContainSingle().Subject;
    run.Start.Should().BeEquivalentTo(new { App, Kind = InstallRunKind.Install, WorkloadName = "Fooocus", TargetFolder = @"C:\Installs\Fooocus", SoftwareType = "Fooocus" },
        o => o.ExcludingMissingMembers());
    run.Lines.Select(l => l.Message).Should().Contain("Cloning");
    run.CompleteCalls.Should().Be(1);
    run.End!.Should().BeEquivalentTo(new { Outcome = InstallRunOutcome.Completed, Headline = "Installation complete", Message = "done",
        OutcomeText = "Completed: done", RepositoryPath = @"C:\Installs\Fooocus\Fooocus" }, o => o.ExcludingMissingMembers());
    run.End.Report.Should().ContainSingle();
    session.HistoryRunId.Should().Be(run.Id);
    session.Phase.Should().Be(InstallPhase.Completed);
}

[Fact] public async Task A_failed_run_is_completed_as_failed()
    // orchestrator returns Failure("no Python") -> Outcome Failed, Headline "Installation failed", OutcomeText "Failed: no Python"

[Fact] public async Task A_cancelled_run_is_completed_as_cancelled()
    // orchestrator throws OperationCanceledException -> Outcome Cancelled, Headline "Cancelled", Message "Installation cancelled."

[Fact] public async Task A_run_whose_orchestrator_throws_is_completed_as_failed()
    // throws InvalidOperationException("boom") -> Outcome Failed, Message "Installation failed: boom"

[Fact] public async Task A_models_only_run_records_its_kind_and_headline()
    // PlanAsync(WizardMode.ModelsOnly), Success("ok") -> Kind ModelDownload, Headline "Download complete"

[Fact] public async Task The_catalog_line_is_in_the_record_and_in_its_log()
    // session built with catalog: new FakeCatalogProvenance(...) as Install/InstallSessionCatalogTests.cs does
    // run.Start.Catalog is that text, and run.Lines contains it too (appended after the record began)

[Fact] public async Task Every_line_the_run_buffered_reached_the_record()
    // run.Lines.Select(Message) equals session.LogLines.Select(Message) minus nothing:
    // both start with the same first line and the record's last line is "Log saved to: ..." when a log file was written
    // (use a real temp folder as TargetFolder so WriteLogFile writes one)

[Fact] public async Task A_run_that_fails_before_it_reaches_the_orchestrator_is_still_recorded()      // Review Focus 1
    // a plan whose module throws in Contribute (register one IWizardModule fake that throws InvalidOperationException("bad module"))
    // -> exactly one run, Outcome Failed, Message contains "bad module", orchestrator never called

[Fact] public async Task A_history_that_throws_never_stops_a_run_from_ending()                        // Review Focus 2
{
    var history = new RecordingInstallHistory { ThrowEverywhere = true };
    var session = new InstallSession(orchestrator.Object, history: history, app: App);
    var changed = 0; session.Changed += () => changed++;

    await session.StartAsync(plan);

    session.Phase.Should().Be(InstallPhase.Completed);
    session.Result!.IsSuccess.Should().BeTrue();
    session.HistoryRunId.Should().BeNull();
    changed.Should().BeGreaterThan(0);
}

[Fact] public async Task Without_a_history_nothing_is_recorded_and_the_run_is_as_before()
    // new InstallSession(orchestrator.Object) -> Completed, HistoryRunId null

[Fact] public async Task A_second_run_gets_its_own_record()
    // two StartAsync calls with two plans -> two runs, HistoryRunId is the second's
```

- [ ] **Step 3: See them fail.** `dotnet build DiffusionNexus.Installer.slnx`; expected: missing members.
- [ ] **Step 4: Implement** `InstallRunKinds`, the session changes, `HistoryRunId`, the `InstallLogFile` line and the factory.
- [ ] **Step 5: Build and test.** `dotnet build DiffusionNexus.Installer.slnx`, then `dotnet test DiffusionNexus.Installer.slnx --no-build --filter "FullyQualifiedName~Install|FullyQualifiedName~DependencyInjection"`. Expected: the new tests pass; every existing `InstallSession*`, `InstallLogFile*` and DI test passes unchanged.
- [ ] **Step 6: Commit and push.** `feat(history): the session records every run (#51)`.

---

### Task 2: Open a file, register the history, the install screen's headline and hint

**Files:**
- Modify: `DiffusionNexus.Installer.Core/Host/IPostInstallActions.cs`, `DiffusionNexus.Installer.Electron/Services/ElectronPostInstallActions.cs`, `DiffusionNexus.Installer.Electron/Program.cs`, `DiffusionNexus.Installer.Electron/Components/Wizard/InstallStage.razor`
- Test: `DiffusionNexus.Installer.Tests/Components/InstallStageTests.cs` (add), existing heading tests unchanged

**Interfaces:**
- Consumes: Task 1; SDK `AddDiffusionNexusInstallHistory()`, `InstallRunHeadline`, `InstallRunOutcome`.
- Produces:

```csharp
// IPostInstallActions
/// <summary>Opens <paramref name="filePath"/> with the program Windows uses for it. Throws if it cannot.</summary>
void OpenFile(string filePath);
```

Details:

- `ElectronPostInstallActions.OpenFile`: `Process.Start(new ProcessStartInfo(filePath) { UseShellExecute = true })`.
- `Program.cs`, next to `AddDiffusionNexusUserSettings()` and before `AddInstallerCore()`: `builder.Services.AddDiffusionNexusInstallHistory();` and `builder.Services.AddSingleton(new InstallRunApp("Easy Workload Installer", AppVersion.Display));`. Add a comment that both stay here on purpose (see Global Constraints).
- `InstallStage.razor`: the `<h2>` of the result panel takes its text and class from `InstallRunHeadline.For(InstallRunKinds.From(Run.Plan.Selection), result, rows)`: text = the verdict's `Headline` (or "Result" while `result` is null), class = `result-ok` when the outcome is `Completed`, else `result-bad`. Remove the helper methods that nothing uses afterwards; keep the ones the buttons still use (`SomethingFailedOnUpdate`).
- Under the "Full log saved as ..." hint, when the run is not running and `Session.HistoryRunId` is an id: `<p class="panel-hint history-hint" data-role="history-hint">This run is in <a href="/history/@id">History</a>.</p>`.

- [ ] **Step 1: Write the failing tests** in `InstallStageTests`:

```csharp
[Fact]
public void A_finished_run_that_was_recorded_links_to_its_history_page()
{
    _session.SetupGet(s => s.Phase).Returns(InstallPhase.Completed);
    _session.SetupGet(s => s.Result).Returns(InstallationResult.Success("done"));
    _session.SetupGet(s => s.HistoryRunId).Returns("20261211-130502Z-7c1e9a0b");

    var cut = RenderStage();     // the file's existing render helper

    cut.Find("[data-role=history-hint]").TextContent.Should().Contain("This run is in History.");
    cut.Find("[data-role=history-hint] a").GetAttribute("href").Should().Be("/history/20261211-130502Z-7c1e9a0b");
}

[Fact] public void A_running_install_has_no_history_hint()          // Phase Running, HistoryRunId set -> no [data-role=history-hint]
[Fact] public void A_run_that_was_not_recorded_has_no_history_hint() // Phase Completed, HistoryRunId null -> none
```

- [ ] **Step 2: See them fail**, then **Step 3: implement.**
- [ ] **Step 4: Build and test.** `dotnet test DiffusionNexus.Installer.slnx --no-build --filter "FullyQualifiedName~InstallStage|FullyQualifiedName~UpdateConfirm|FullyQualifiedName~InstallPage|FullyQualifiedName~DependencyInjection"`. Expected: all pass; no heading test was edited.
- [ ] **Step 5: Commit and push.** `feat(history): the install screen links to the run's record (#51)`.

---

### Task 3: The History screen

**Files:**
- Create: `DiffusionNexus.Installer.Electron/Components/Pages/History.razor`
- Modify: `DiffusionNexus.Installer.Electron/Components/Shared/TopBar.razor`, `DiffusionNexus.Installer.Electron/wwwroot/app.css`
- Test: `DiffusionNexus.Installer.Tests/Components/HistoryPageTests.cs`, `Components/TopBarTests.cs` (add)

**Interfaces:**
- Consumes: `IInstallHistory.ListAsync / ReadLogAsync / LogPath`; `InstallHistoryView.Build(entries, problemsOnly, app) : InstallHistoryPage(Rows, AllCount, ProblemsCount, AllAppsCount, Apps, App)` (`App` is the app choice that was applied; null = all apps); `InstallRunText.KindLabel / Badge / Message(entry, zone = null) / Duration / When(startedAt, now, zone = null) / IsProblem` (a null zone is the machine's local time zone; the pages pass none, the tests pass a fixed one where a time is asserted); `IPostInstallActions.OpenFolder / OpenFile`; `IClipboard`; `IInstallSession` (`Phase`, `Changed`); `InstallRunApp` (this app, to mark other apps' tags).
- Produces: the route `/history` and these hooks for tests and for Task 4:

| Element | Selector |
|---|---|
| a row | `[data-role=history-row]` with `data-id="<id>"` |
| the app tag in a row | `[data-role=row-app]`; class `history-app-other` when the app is not this one |
| the badge | `[data-role=row-badge]`; class `history-badge-ok` (Completed), `history-badge-bad` (Failed), `history-badge-warn` (CompletedWithProblems), `history-badge-muted` (Cancelled, Running, DidNotFinish) |
| the message | `[data-role=row-message]` |
| the buttons | `[data-role=row-view]` (an `<a href="/history/<id>">`), `[data-role=row-open-log]`, `[data-role=row-copy-log]`, `[data-role=row-open-folder]` |
| the reason under a disabled button | `[data-role=row-reason]` |
| the pills | `[data-role=pill-all]`, `[data-role=pill-problems]`, `[data-role=pill-all-apps]`, `[data-role=pill-app]` with `data-app="<name>"`; the chosen one of each group has class `on` |
| the empty lines | `[data-role=history-empty]` |
| an action's error | `.validation-error` |

Page rules (spec 5.2):

- A side trip: `@page "/history"`, the root `<div class="shell history-shell">` with `<BackLink />` in its header, as `Components/Pages/Home.razor` does; no `ScreenShell`, no `TopBar`. `.history-shell` widens the shell to 1100 px.
- `OnInitializedAsync` loads the list. The page subscribes to `Session.Changed` and reloads when the phase leaves `Running` (compare with the last phase it saw); unsubscribe in `Dispose` with the same method group.
- Rows and pill numbers come from one `InstallHistoryView.Build` call per render state. A pill shows its text and number, for example "All 7", "Problems 3", "All apps 7", "Easy Workload Installer 6". The app pills and their divider are rendered only when `page.Apps` is not empty. The active app pill is the one whose name equals `page.App` ("All apps" when it is null), not the page's own field: the SDK treats a chosen app that is no longer in the history as "All apps", and the page takes its field from `page.App` after every build, so a stale choice cannot leave the screen empty with no pill to click.
- Row left column: `InstallRunText.When(record.StartedAt, DateTimeOffset.Now)`, `InstallRunText.Duration(entry)`, the app tag. Middle: workload name, `InstallRunText.KindLabel`, the folder, badge = `InstallRunText.Badge(entry)`, message = `InstallRunText.Message(entry)`.
- Open folder is disabled, with "This folder does not exist.", when `Directory.Exists(record.TargetFolder)` is false (checked per render of the row list, not cached). Open log and Copy log are disabled, with "No log was saved for this run.", when `entry.HasLog` is false. A row shows at most one reason line per cause.
- Copy log: `await History.ReadLogAsync(id)` → `Clipboard.SetTextAsync`; "Copied" beside the button for 2.5 s, as `InstallStage.razor` does; the button is not rendered when `Clipboard.IsAvailable` is false. Open log: `Actions.OpenFile(History.LogPath(id))`. Every action goes through one helper that turns an exception into `Could not <what>: <message>` in a `.validation-error` line, as `InstallStage.Act` does. A null log path or text at click time shows "No log was saved for this run." as the error.
- Empty: no entries at all → "Nothing has been run yet."; entries but no rows → "No runs match these filters."
- `TopBar.razor`: `<a class="top-bar-btn" href="/history">History</a>` between the Feedback button and the Licences link.
- CSS: new rules under a `/* --- history --- */` comment for `.history-shell`, the pill row, the row grid (three columns: when, what, actions), the badges, the app tag and the reason line, with the colours of the mock-up and the existing variables. Reuse `btn-primary`, `btn-secondary`, `btn-small`, `panel-hint`.

- [ ] **Step 1: Write the failing tests.** `HistoryPageTests : BunitContext`. Register a `RecordingInstallHistory`, `Mock<IPostInstallActions>`, `Mock<IClipboard>` (available), `Mock<IInstallSession>` (Phase `Idle`), `new InstallRunApp("Easy Workload Installer", "3.0.16")` and `new ReturnTarget(new StubCatalogUpdateCoordinator())` (as `LicensesPageTests` does). Build entries with a helper `Entry(string id, string app, InstallRunStatus status, string folder, bool hasLog = true)`; use start dates in 2025 so the date text does not depend on today. The fixture `Seven` is the mock-up's list: six by "Easy Workload Installer" (Completed, Failed, CompletedWithProblems, Completed, Cancelled, DidNotFinish) and one by "DiffusionNexus Studio" (Completed).

```csharp
[Fact] public void It_lists_the_runs_it_was_given_in_order()
    // 7 rows, data-id in the order of the fixture; the title is "History"; the line "The newest 50 runs are kept." is there

[Fact] public void A_row_says_who_ran_what_where_and_how_it_ended()
    // first row: contains the workload name, "Install", the folder, the app tag "Easy Workload Installer" without history-app-other,
    // badge text "Installation complete" with class history-badge-ok, [data-role=row-view] href "/history/<id>"

[Fact] public void Another_apps_run_is_tagged_as_such()               // the Studio row's tag has class history-app-other

[Fact] public void The_pills_show_the_numbers_of_their_rows()
    // pill-all "All 7", pill-problems "Problems 3", pill-all-apps "All apps 7",
    // pill-app[data-app='Easy Workload Installer'] "Easy Workload Installer 6", pill-app[data-app='DiffusionNexus Studio'] "DiffusionNexus Studio 1"

[Fact] public void The_two_filter_groups_combine()
    // click pill-problems -> 3 rows, pill-app Studio shows "DiffusionNexus Studio 0"; click it -> 0 rows and "No runs match these filters."
    // click pill-all -> 1 row (the Studio run), pill-all shows "All 1"

[Fact] public void With_runs_from_one_app_there_are_no_app_pills()    // six installer entries -> no pill-all-apps, no pill-app
[Fact] public void An_empty_history_says_so()                         // "Nothing has been run yet.", no pills row numbers above zero

[Fact] public void A_folder_that_does_not_exist_disables_open_folder_and_says_why()        // Review Focus 4
    // folder @"Q:\nope" -> row-open-folder is disabled, row-reason contains "This folder does not exist."
[Fact] public void An_existing_folder_opens()
    // folder = a temp dir -> click row-open-folder -> _actions.Verify(a => a.OpenFolder(folder), Times.Once)

[Fact] public void A_run_without_a_log_disables_both_log_buttons()    // hasLog false -> both disabled, "No log was saved for this run."
[Fact] public void Open_log_opens_the_saved_file()                    // verifies OpenFile(@"X:\history\<id>.log.txt")
[Fact] public void Copy_log_copies_the_saved_text_and_says_copied()   // Logs[id] = "the log" -> SetTextAsync("the log"), "Copied" shown
[Fact] public void Without_a_clipboard_there_is_no_copy_button()
[Fact] public void A_failed_action_is_a_message_not_a_crash()
    // OpenFile throws InvalidOperationException("no viewer") -> .validation-error contains "Could not open the log: no viewer"; rows still rendered

[Fact] public void A_run_still_going_in_another_app_renders()         // Review Focus 3
    // Entry(app: "Some Future App", status: Running) plus one installer run -> badge "Running" with history-badge-muted,
    // message starts with "Started ", the app pills appear with "Some Future App 1"

[Fact] public void A_run_ending_while_the_page_is_open_reloads_the_list()
    // Phase Running at first; add an entry to the history; set Phase to Completed and raise Changed -> the new row appears
```

`TopBarTests`: `The_bar_links_to_the_history` → `a[href='/history']` with text "History", placed before `a[href='/licenses']` in document order.

- [ ] **Step 2: See them fail**, **Step 3: implement.**
- [ ] **Step 4: Build and test.** `dotnet test DiffusionNexus.Installer.slnx --no-build --filter "FullyQualifiedName~HistoryPage|FullyQualifiedName~TopBar|FullyQualifiedName~Stylesheet"`. Expected: all pass.
- [ ] **Step 5: Commit and push.** `feat(history): the History screen (#51)`.

---

### Task 4: One run's page

**Files:**
- Create: `DiffusionNexus.Installer.Electron/Components/Pages/HistoryRun.razor`
- Modify: `DiffusionNexus.Installer.Electron/wwwroot/app.css` (only if a rule is missing)
- Test: `DiffusionNexus.Installer.Tests/Components/HistoryRunPageTests.cs`

**Interfaces:**
- Consumes: `IInstallHistory.GetAsync / ReadLogAsync / LogPath`; `InstallRunText`; `IPostInstallActions`; `IClipboard`; the styles and the action-error pattern of Task 3.
- Produces: the route `/history/{Id}` and these hooks: `[data-role=run-heading]`, `[data-role=run-summary]`, `[data-role=run-facts]`, `[data-role=run-log]` (the `<pre>`), `[data-role=run-log-note]`, `[data-role=run-report]` (the table), `[data-role=run-report-hint]`, `[data-role=run-missing]`, `[data-role=run-open-log]`, `[data-role=run-copy-log]`, `a[data-role=run-back]` (href `/history`).

Page rules (spec 5.3):

- Same shell as Task 3 (`shell history-shell`), but the link at the top is "← Back to History" to `/history`, not `BackLink`.
- Loads on `OnParametersSetAsync` (the `Id` can change while the page instance is reused). `GetAsync` null → only the back link and "This run is no longer in the history."
- Heading: `InstallRunText.Badge(entry)`; class `result-ok` for Completed, no class for Running, `result-bad` for every other status.
- Summary line: workload name · `KindLabel` · `When` · `Duration`.
- Facts (a `<dl>`): Message (`InstallRunText.Message`), Install folder (with " (does not exist)" when it does not), Catalog (only when the record has one), App (`<name> <version>`).
- Log panel: `const int VisibleLogLines = 1000`. Read the log text once per load; split into lines; show the last 1000 joined by `\n` in `<pre class="install-log">`. When there are more: "Showing the last 1,000 of N lines. Open log shows all." above the box. No log → the box is not rendered, the two buttons are disabled and "No log was saved for this run." is shown.
- Report panel: the same table markup as `InstallStage.razor` (`table.report`, a `report-warning` row class for `IsWarning`). No rows and status Running or DidNotFinish → "The report is saved when a run ends."
- Two columns with `install-split`, as the install screen.

- [ ] **Step 1: Write the failing tests** (`HistoryRunPageTests : BunitContext`, same service setup as Task 3; render with `p => p.Add(x => x.Id, id)`):

```csharp
[Fact] public void It_shows_the_run_its_facts_its_log_and_its_report()
    // a Failed entry with Headline "Installation failed", Message "could not download Python", catalog "Catalog v8 (Stable, 51e1684)",
    // two report rows (one IsWarning), Logs[id] = three lines
    // -> run-heading "Installation failed" with class result-bad; run-facts contains the message, the folder, the catalog and "Easy Workload Installer 3.0.16";
    //    run-log contains the three lines; run-report has two body rows, one with class report-warning; no run-log-note

[Fact] public void A_completed_run_has_the_ok_colour()               // class result-ok
[Fact] public void A_long_log_shows_its_last_thousand_lines_and_says_so()
    // 12,345 lines "line 1".."line 12345" -> run-log starts with "line 11346", ends with "line 12345";
    // run-log-note is "Showing the last 1,000 of 12,345 lines. Open log shows all."

[Fact] public void A_run_that_did_not_finish_explains_its_empty_report()
    // DidNotFinish, no rows -> heading "Did not finish", run-report-hint "The report is saved when a run ends.", the log is shown

[Fact] public void A_run_without_a_log_says_so()                     // HasLog false -> both buttons disabled, "No log was saved for this run."

[Theory]                                                              // Review Focus 5
[InlineData("20250101-000000Z-ffffffff")]                             // valid shape, no such run
[InlineData(@"..\x")]
[InlineData("not-an-id")]
public void An_id_that_is_no_run_says_the_run_is_gone(string id)
    // run-missing "This run is no longer in the history."; a[data-role=run-back] href "/history"; no run-heading

[Fact] public void Open_log_and_copy_log_act_on_the_saved_file()     // OpenFile(path) once; SetTextAsync(the whole text, not the last 1000 lines)
[Fact] public void The_way_back_leads_to_the_history()               // a[data-role=run-back] href "/history"
[Fact] public void A_changed_id_loads_the_other_run()                // re-render with another Id -> the other heading
```

- [ ] **Step 2: See them fail**, **Step 3: implement.**
- [ ] **Step 4: Build, then the whole suite:** `dotnet build DiffusionNexus.Installer.slnx` and `dotnet test DiffusionNexus.Installer.slnx --no-build`. Expected: no failures, no new warnings.
- [ ] **Step 5: Commit and push.** `feat(history): a page per run (#51)`.

---

### Task 5: Smoke steps, on-screen check, pull request

**Files:**
- Modify: `docs/manual-smoke.md` (new section `## 13. Install history (#51, SDK #108)` after section 12)

- [ ] **Step 1: Write section 13** in the file's style (numbered steps, each with **Expect:**). Steps:
  1. Start an install into a folder on a drive that does not exist (or pull the network before Python downloads) so it fails before its folder exists. **Expect:** History lists it as failed with its message; View shows the log and the report; Open log opens the file.
  2. The `C:\ComfyUI` case: as a standard user, choose `C:\ComfyUI`, let it fail early. **Expect:** no log file beside the install, and the run is in History with its log.
  3. A successful install into a scratch folder. **Expect:** the log file in the install folder as before; the hint "This run is in History." on the result panel leads to the run; Open folder opens the scratch folder.
  4. End the installer in Task Manager during a run, start it again, open History. **Expect:** the run says "Did not finish" and its log ends where the run stopped.
  5. Close the installer with the window's X during a run and confirm. **Expect:** after a restart the run says "Cancelled", not "Did not finish".
  6. Copy a record's two files in `%LocalAppData%\ITL-Shared\install-history\` to a new valid id and change `app.name` in the copy to "DiffusionNexus Studio". **Expect:** the app pills appear, the copy's tag is coloured, and every pill's number equals the rows its click shows.
  7. Delete the scratch folder of step 3 and reopen History. **Expect:** Open folder is greyed out with "This folder does not exist."
  8. Replace a record's log by a 20 MB text file and press Copy log, then View. **Expect:** the clipboard holds the whole text; the page shows the last 1,000 lines with the note and stays responsive.
  9. Open History from the top bar while an install is running, then Back. **Expect:** the install screen again, still running; the running install is in the list as "Running".
- [ ] **Step 2: Run the app and do steps 3, 4, 6, 7 and 9 on screen** (BenQ rules in Global Constraints; a scratch install folder, never a real one; a small workload). Use the `run` skill or the repo's usual start (`dotnet run --project DiffusionNexus.Installer.Electron`). Keep a window capture of the History screen and of one run page for the PR. Steps 1, 2, 5 and 8 stay for the owner; say so in the report. If step 8 is tried and Copy log fails for a large log, stop and report: the spec names the fallback (writing the clipboard from the .NET side through Electron) and the session model decides.
- [ ] **Step 3: Release build as CI does it:** `dotnet build DiffusionNexus.Installer.slnx -c Release -p:UseLocalSDK=false` and `dotnet test DiffusionNexus.Installer.slnx -c Release --no-build`. Expected: green.
- [ ] **Step 4:** Check line endings did not flip (`git diff --numstat origin/main...HEAD` against the same with `-w`). Commit `docs: smoke steps for the install history (#51)` and push.
- [ ] **Step 5:** `gh auth switch --user Into-The-Latent`; open the PR into `main`: title `Install history: every run's log and outcome in one place (#51)`. Body: what the user sees (three bullets), what changed from the issue's text (spec section 11), the SDK version it needs, the test results, which smoke steps were done on screen and which are owed, the two captures, `Closes #51`, and the line `🤖 Generated with [Claude Code](https://claude.com/claude-code)`.
- [ ] **Step 6:** Report back: changes per file, build and test output, the smoke steps done, open points. Do not merge.

## Out of scope

- Any change in the SDK repo or the Studio repo. A missing or wrong SDK member is a stop-and-report, not a local workaround.
- Deleting records, a search box, a setting for the limit, remembering the filter, a live-updating row.
- The Feedback dialog, uploading logs.
- The installer's version number and any release.

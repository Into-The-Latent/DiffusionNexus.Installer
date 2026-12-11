# Install history: design

Date: 2026-12-11. Status: approved by the owner on 2026-12-11.
Issues: Installer #51 ("Install history: keep every run's log and outcome in one place"), SDK #108 (the
SDK's part), Studio #25 (Studio's History tab, later).
Plans: `docs/superpowers/plans/2026-12-11-install-history-installer.md` (this repo) and
`docs/superpowers/plans/2026-12-11-install-history-sdk.md` (SDK repo).
Mock-up: `assets/2026-12-11-install-history/mockups/install-history-v3.html` (open it in a browser; the
five screens are clickable). Where this document and the mock-up disagree, this document wins; the
differences are listed in section 11.

## 1. Why

After an install the only lasting record is the log file in the install folder. It is missing exactly
when it is needed: the folder was never created, the folder could not take the file (the `C:\ComfyUI`
case since PR #50), the install was deleted later, or the installer died before it wrote the file.
A user who asks "why did yesterday's install fail?" has nothing to look at, and support has nothing to
ask for.

The fix is a history: every run is recorded in a place that can always be written, and the installer
shows those records on a screen of its own.

A second reason shapes how it is built. DiffusionNexus Studio (the rebuild of the main app) will
install and manage software too. The owner wants one history on the PC that both apps write and both
apps show, with each row saying which app ran it. The two apps stay separate products: the installer
only shows history; managing installs (start, update, repair, remove) is Studio's and is not part of
this work.

## 2. Goals, non-goals, anti-goals

**Goals**

- Every run of the installer (install, update, added workloads, model download) leaves a record with
  its summary, its report table and its full log, whatever happened to the install folder.
- A run that was cut off (crash, kill, power loss) still leaves a record and the log up to that point.
- A History screen in the installer lists the records and opens each one.
- The records are shared: one folder, one format, one implementation in the SDK. Studio can show and
  write the same history later without copying storage code.
- Every row names the app that ran it, and the list can be filtered by app.

**Non-goals** (not in this work)

- Anything in the old DiffusionNexus app (Avalonia). It gets no history, writes none and shows none.
- Studio's screen and Studio's own recording. They are described in section 8 and filed as a Studio
  issue; nothing is built in the Studio repo now.
- Managing installs from the history (start, update, repair, remove).
- Uploading logs or attaching a record to the Feedback dialog.
- Deleting single records, a "clear history" button, a search box, a setting for the limit of 50.
- Remembering the chosen filter between visits.
- A row that updates live while its run goes. The list is read when the screen opens and when a run of
  this installer ends.

**Anti-goals** (would make it a failure even if it works)

- History that makes an install fail, hang, slow down noticeably or end with a wrong outcome.
- Anything deleted or written outside the history folder.
- Two screens (installer and Studio) that count or word the same records differently.
- A number on a filter pill that differs from the number of rows the click shows.

## 3. Constraints

- The SDK is a published library with no UI framework. New API is additive and goes out as a minor
  version (2.7.0). The SDK's rules apply: results instead of exceptions, Serilog for diagnostics,
  `CancellationToken` on async API, xUnit + FluentAssertions 7.x tests.
- `DiffusionNexus.Installer.SDK.Services` does not reference the Catalog package, where the shared
  root's name (`ITL-Shared`) is defined today.
- The installer's log buffer holds 5000 lines (`InstallSession.MaxLogLines`); the file in the install
  folder is cut to that today.
- The run ends in `InstallSession.StartAsync`'s `finally`. Nothing there may throw or block: the phase
  must still leave `Running`, or the close guard and every later run are stuck.
- Two processes (installer and Studio) can write and read the folder at the same time.
- One issue is delivered by one PR. The work spans two repos, so it needs two issues: a new one in the
  SDK repo and Installer #51.

## 4. Approaches

Three ways were considered for getting runs into a shared history.

- **A. The app hands the run to the SDK (chosen).** The SDK gets a small history part: format, folder,
  begin / append / complete, list, limit. The installer calls it. The install pipeline is not touched,
  so no existing install in any app can break, and the old app records nothing unless someone adds the
  calls. Studio makes the same calls later.
- **B. The SDK's install pipeline records by itself.** No calls needed in any app. Rejected: it changes
  the code every install in every app runs through, the old app would start writing records although it
  is on fixes only, and the lines the installer adds itself (catalog line, model check notes, "Log saved
  to") would be missing.
- **C. Each app carries its own copy of the storage code.** Rejected: two implementations of one file
  format drift apart (naming, limit, what counts as a problem), which defeats a shared history.

For the screen, a shared UI package was ruled out: the SDK has no UI framework and the two shells look
different. Each app writes its own markup; everything that decides what the screen says (status,
headline, filter, counts) is plain code in the SDK.

The owner chose A on 2026-12-11.

## 5. What the user sees in the installer

### 5.1 Entry

- The top bar (`TopBar.razor`) gets a "History" link to `/history`, placed between "Feedback" and
  "Licences". It is on every screen that carries the bar, including the wizard and a running install.
- When a run has ended, the result panel of the install screen (`InstallStage.razor`) shows one more
  hint line, "This run is in History." with a link to `/history/{id}`. It is shown only when the run
  was recorded.

### 5.2 History screen (`/history`)

A side trip like `/updates` and `/licenses`: its own plain page with the Back link (`BackLink`), no
top bar, and no `ScreenShell`. It is wider than the other side trips (content up to about 1100 px),
because rows carry actions.

- Title "History", one line below: "Every install, update and model download this PC has run, with its
  full log."
- **Filter pills**, in one row:
  - Status: "All N" and "Problems N". Problems are runs that failed, finished with problems, or did not
    finish. A cancelled run is not a problem.
  - A divider, then app pills: "All apps N" and one pill per app found in the records, for example
    "Easy Workload Installer N" and "DiffusionNexus Studio N". The app pills are built from the
    records, never hard-coded. They are not shown when all records come from one app.
  - The two groups combine. Every number is the number of rows a click on that pill shows with the
    other group's choice applied.
  - The screen always opens on "All" and "All apps".
  - At the right end of the row: "The newest 50 runs are kept."
- **Rows**, newest first by start time. Each row shows:
  - Start date and time (local), the duration ("took 11 min", "stopped after 6 min" for a cancelled
    run), and a small tag with the app's name. "Local" is the PC's time zone with its summer-time
    rule, so a run from before a clock change shows the time the clock showed then, the same time its
    log says.
  - The workload name and the kind of run: "Install", "Model download", "Update", "Added workloads".
  - The folder the user chose.
  - A coloured badge with the headline and, next to it, the run's message. The headline is the same
    text the install screen's result heading showed for that run ("Installation complete", "Some
    downloads failed", "Update failed", "Cancelled", ...).
  - Two states exist only here:
    - **Running:** badge "Running", text "Started HH:mm in <app name>."
    - **Did not finish:** badge "Did not finish", text "The app was closed or stopped during this run.
      The log ends where it stopped."
- **Row actions**
  - **View** opens `/history/{id}`.
  - **Open log** opens the saved log file with the program Windows uses for `.txt`.
  - **Copy log** copies the saved log's text. Hidden where there is no clipboard, as on the install
    screen. Shows "Copied" for a moment, as on the install screen.
  - **Open folder** opens the chosen folder. When the folder does not exist the button is disabled and
    a small line under it says "This folder does not exist."
  - Open log and Copy log are disabled with "No log was saved for this run." when the record has no
    log file.
  - A failed action shows a message on the screen ("Could not open the log: ..."); it never takes the
    page down.
- **Empty states:** no records at all: "Nothing has been run yet." Filters that match nothing: "No
  runs match these filters."
- The list is read when the screen opens, and again when a run of this installer ends while the screen
  is open.

### 5.3 One run (`/history/{id}`)

- "Back to History" link.
- The headline as the page heading, in the result colours the install screen uses.
- One line: workload, kind, start time, duration.
- Facts: Message, Install folder (with "does not exist" when it does not), Catalog (the catalog line
  the run recorded), App (name and version, for example "Easy Workload Installer 3.0.16").
- Two columns, as on the install screen:
  - **Log** with Open log and Copy log. The box shows the last 1000 lines of the saved log. When the
    log is longer, a line above the box says "Showing the last 1,000 of N lines. Open log shows all."
  - **Report**: the same table as on the install screen (Planned operation, Result, Comment, warning
    rows marked). For a run that is running or did not finish, the table is empty and a hint says "The
    report is saved when a run ends."
- An id that matches no record shows "This run is no longer in the history." and the Back link.

## 6. Storage (SDK)

### 6.1 Folder and files

- Folder: `%LocalAppData%\ITL-Shared\install-history\`. It sits beside the `format-N` catalog folders
  both apps already share. Flat, no subfolders, no index file. The folder is created on the first
  record.
- Two files per run, named by the run's id:
  - `<id>.json`: the record.
  - `<id>.log.txt`: the log.
- The id is `yyyyMMdd-HHmmssZ-xxxxxxxx`: the run's start in UTC and eight lower-case hex characters
  from a new GUID. Example: `20261211-130502Z-7c1e9a0b`. UTC so that names sort by time across a
  clock change; the random part so two apps starting in the same second cannot collide.
- An id is valid only if it matches that exact shape. Every read by id (the page route passes one in)
  checks the shape first and treats anything else as "no such run". Nothing built from an unchecked id
  ever reaches the file system.

### 6.2 The record (`<id>.json`)

UTF-8 without BOM, indented, camelCase names, enums as strings.

| Field | Meaning |
|---|---|
| `schema` | `1`. |
| `id` | The id above. |
| `app.name`, `app.version` | The app that ran it, as the app states them. |
| `kind` | `Install`, `ModelDownload`, `Update`, `Extend`. |
| `workloadName` | What the install-folder log's "Workload:" line says today. |
| `workloadId` | The workload's Guid, when there is one. |
| `softwareType` | The repository type (ComfyUI, Forge, ...), as text. |
| `targetFolder` | The folder the user chose. |
| `startedAt` | Start, with offset. |
| `processId`, `processStartedAt` | The writing process, to tell "running" from "did not finish". |
| `catalog` | The run's catalog line, when it has one. |
| `endedAt` | End, with offset. Absent until the run ends. |
| `outcome` | `Completed`, `CompletedWithProblems`, `Failed`, `Cancelled`. Absent until the run ends. |
| `headline` | The result heading, as text. Absent until the run ends. |
| `message` | The result's message. Absent until the run ends. |
| `repositoryPath` | Where the software was installed, when the run got that far. For Studio's later use. |
| `report` | The report rows: planned operation, category, outcome, comment, warning flag. |

Rules for change:

- A reader ignores fields it does not know. Adding a field never raises `schema`.
- The two apps pin different SDK versions, so a reader meets enum names a newer SDK wrote (decided
  while building, 2026-12-11). An unknown `kind` is listed with the label "Other". A report row with an
  unknown category or outcome is kept. Only an unknown `outcome` of the run hides the record, because
  the reader could not give it the right badge. Adding an outcome does not raise `schema`: an older
  reader already skips such a run record by record, and a raised `schema` would hide every run of the
  newer app, also the ones with an outcome the older app knows.
  A value's name is never changed once a release has written it; names are read without regard to case.
- A reader closes a record within milliseconds, whatever the thread of its caller is doing: it reads
  the file into memory and closes it before anything else. (A history screen with a busy UI thread
  otherwise keeps a record open long enough to cost the other app's run its outcome; found in review.)
- A reader does not trust what a record contains: a record without an app, an app name, a workload name
  or a target folder is skipped like an unparsable one. A record is known by its file name, whatever
  its `id` field says.
- `schema` is raised only when an older reader would misread a record. A reader skips records with a
  `schema` above its own; they do not appear in its list. They still count for the limit (6.5).
- A record that cannot be parsed is skipped the same way and logged once.

### 6.3 Status

The status is worked out when a record is read; it is not stored.

- `outcome` present: the status is that outcome.
- `outcome` absent and the writing process is alive (a process with `processId` exists and its start
  time matches `processStartedAt` within two seconds): **Running**.
- `outcome` absent and no such process: **DidNotFinish**.

The liveness check sits behind a small seam so tests can decide it.

### 6.4 The log (`<id>.log.txt`)

The log is written while the run goes, not at the end, so a run that is cut off keeps its log.

- At the start, a header:

  ```
  <app name> - Installation Log
  Started: 2026-12-11 14:05:02
  App: Easy Workload Installer 3.0.16
  Run: Install
  Workload: ComfyUI - Krea 2 Turbo
  Install folder: C:\ComfyUI
  ============================================================
  ```

- Then one line per log line, in the format the installer uses today:
  `[HH:mm:ss] [Level] message`. Local time, invariant culture. This format moves into the SDK as one
  function, and the installer's `InstallLogFile` calls it, so there is one line format everywhere.
- At the end, a footer:

  ```
  ============================================================
  Outcome: Failed: Installation failed: could not download Python.
  Finished: 2026-12-11 14:05:42
  ```

  The outcome text is what the install-folder log's "Outcome:" line says today.
- UTF-8 without BOM. Each line is flushed to the operating system as it is written (no explicit disk
  sync), so a crashed process loses nothing it had written.
- The file is opened so that other processes can read it and delete it while it is being written.
- The history log is complete: it is not cut to 5000 lines. It is capped at 20 MB instead. When the
  cap is reached, one line says "[The log reached 20 MB; later lines are not saved here.]" and the
  following lines are dropped. The footer is still written.

The log file in the install folder is unchanged: same place, same name, same text as today.

### 6.5 The limit

- When a run begins and its record has been written, the newest 50 records are kept and older ones are
  deleted: the `.json`, the `.log.txt`, and any leftover temporary file of that id.
- "Newest" goes by file name, which needs no parsing. Records the reader cannot read count too.
- Only files in the history folder whose names start with a valid id are ever deleted. A file that
  cannot be deleted (open in another program) is left for the next run.
- A run never deletes its own files, also when its start time is older than the 50 newest (a clock that
  was set back). A limit below 1 counts as 1. (Added while building, 2026-12-11.)

### 6.6 Writing safely

- The record is written to `<id>.json.tmp` and then moved over `<id>.json`, so a reader never sees half
  a record. It is written twice per run: at the start and at the end.
- Windows refuses that move while another program has the record open, whatever sharing the reader
  asked for (found while building, 2026-12-11). The move is therefore tried up to five times, 100 ms
  apart. A reader holds a record for milliseconds, so this covers the other app's history screen. If a
  program holds the record for longer than that, the run keeps its log but not its outcome, and shows as
  "Did not finish".
- When the record was deleted while the run was going (by the user, or by the other app's limit), the
  end of the run does not write it again. A record never comes back without its log.
- Nothing on the writing side throws: begin, append and complete catch everything, log once through
  Serilog and carry on. After the first failed write a run stops trying, so a broken folder costs one
  attempt, not one per log line.
- A folder that cannot be created or written gives a run object that does nothing and has no id.
- Reading returns an empty list or "no such run" on failure, and logs it. Only cancellation propagates.

## 7. Code

### 7.1 SDK (repo `DiffusionNexus.Installer.SDK`, new issue, version 2.7.0)

New, all additive. Names are fixed here; exact signatures are the builder's, within the rules below.

- **`DiffusionNexus.Installer.SDK.Models/History/`**: the record types and enums: `InstallRunRecord`,
  `InstallRunApp` (name, version), `InstallRunKind`, `InstallRunOutcome`, `InstallRunStatus`
  (`Running`, `DidNotFinish`, `Completed`, `CompletedWithProblems`, `Failed`, `Cancelled`),
  `InstallRunStart`, `InstallRunEnd`, `InstallRunEntry` (a record plus its status and whether it has a
  log).
- **`DiffusionNexus.Installer.SDK.Services/History/`**:
  - `IInstallHistory`
    - `Begin(InstallRunStart)` returns an `IInstallRun`. Synchronous, never throws, never null.
    - `ListAsync(ct)`: entries, newest first.
    - `GetAsync(id, ct)`: one entry or null.
    - `ReadLogAsync(id, ct)`: the log's text or null.
    - `LogPath(id)`: the log file's path or null, for "Open log".
  - `IInstallRun`
    - `Id` (null when the run could not be recorded).
    - `AppendLog(timestamp, level, message)`. Synchronous, never throws, safe from several threads.
    - `Complete(InstallRunEnd)`. Synchronous, never throws; a second call does nothing.
  - `FileInstallHistory`: the implementation of section 6.
  - `InstallHistoryOptions`: `Folder` (default below) and `MaxRuns` (default 50).
  - `InstallHistoryPaths.Default`: `%LocalAppData%\ITL-Shared\install-history`. The root's name is a
    constant here; a test asserts it equals `CatalogPaths.SharedRootFolderName`.
  - `InstallHistoryView`: pure code. Takes the entries, the status choice and the app choice; returns
    the rows to show and the pills with their numbers (section 5.2's rules, including "no app pills for
    one app"). Both apps' screens use it and add only markup.
  - `InstallRunHeadline`: pure code. Takes the kind, the `InstallationResult` and the report rows;
    returns the headline text and the outcome. It is an exact move of the heading logic that lives in
    `InstallStage.razor` today (section 7.3), with the installer's modes mapped to kinds.
  - `InstallRunText`: pure code for the other words a row shows: the kind's label, the badge, the
    message of a running or cut-off run, the duration ("took 11 min") and the date ("Today, 14:32").
  - `InstallLogText`: the line format, the header and the footer.
  - `AddDiffusionNexusInstallHistory(this IServiceCollection, Action<InstallHistoryOptions>? = null)`:
    registers `IInstallHistory` as a singleton.
- **Tests** in `DiffusionNexus.Installer.SDK.Tests/History/` (section 9).
- **Docs:** a 2.7.0 section in `docs/version-history.md`; the version in `Directory.Build.props` and
  the current-version line in `CLAUDE.md`, in the version PR as the repo does it.

Nothing existing changes in the SDK: the orchestrator, the pipeline and every current type stay as they
are.

### 7.2 Installer Core (`DiffusionNexus.Installer.Core`)

- **`Install/InstallSession.cs`**
  - Takes an optional `IInstallHistory` and an optional `InstallRunApp`, like the optional catalog
    parameter today. Without them it behaves exactly as now.
  - A run begins its record before its first log line is appended, so no line of the run is missing in
    the history log. The record's `catalog` is the text of the run's catalog report row.
  - `Append`, the one place lines enter the buffer, also hands each line to the run.
  - In the `finally`, after `WriteLogFile` (so "Log saved to: ..." is in the history log) and before the
    phase leaves `Running`, the run is completed with the outcome, headline, message, report rows and
    repository path. The headline and outcome come from `InstallRunHeadline`.
  - The call is guarded although the SDK promises not to throw: the phase must leave `Running` whatever
    happens.
  - What the session hands over at the end includes the outcome text for the log's footer: the same
    `<phase>: <message>` string `WriteLogFile` puts into the install-folder log. The SDK prints it as
    given and does not build it from its own outcome enum, so the two logs say the same.
  - `workloadId` is recorded only for a run of one catalog workload. A multi-select or update run works
    on a merged workload object whose Guid is random; it records none.
  - `repositoryPath` is what the result carries, which is filled only on success.
- **`Install/IInstallSession.cs`**: a new member `HistoryRunId` (the id of the current or last run's
  record, or null).
- **`Install/InstallLogFile.cs`**: its line format calls `InstallLogText`. Its output must not change;
  the existing tests prove it.
- **A mapping from `WizardSelection` to `InstallRunKind`**: `FreshInstall` is `Install`, `ModelsOnly`
  is `ModelDownload`, `UpdateExisting` with `UpdateOnly` is `Update`, `UpdateExisting` without it is
  `Extend`.
- **`Host/IPostInstallActions.cs`**: a new member `OpenFile(string path)`, "throws if it cannot", like
  `OpenFolder`. No default implementation: the one real implementation
  (`ElectronPostInstallActions`) must provide it, and the tests use Moq mocks, which need none.
- **`CoreServiceCollectionExtensions.AddInstallerCore`**: the session's factory passes
  `GetService<IInstallHistory>()` and `GetService<InstallRunApp>()`, so a container without them still
  resolves.

### 7.3 Installer Electron (`DiffusionNexus.Installer.Electron`)

- **`Program.cs`**: `AddDiffusionNexusInstallHistory()` and an `InstallRunApp` with the name "Easy
  Workload Installer" and the version from `AppVersion`. Both stay in `Program.cs` and do not move
  into `AddInstallerHostServices`: `DependencyInjectionTests` builds its container from that method
  and runs a real session, and would otherwise write into the user's real history folder. Every test
  that uses a history points `InstallHistoryOptions.Folder` at a temporary folder.
- **`Components/Pages/History.razor`** (`/history`) and **`Components/Pages/HistoryRun.razor`**
  (`/history/{Id}`): section 5. Patterns to follow: `Home.razor` (`/updates`) for a side-trip page with
  `BackLink`; `InstallStage.razor` for the two columns, the report table, Copy log with its "Copied"
  badge, and turning a failed host action into a message.
- **`Components/Shared/TopBar.razor`**: the History link.
- **`Components/Wizard/InstallStage.razor`**: the result heading and its ok/bad colour come from
  `InstallRunHeadline` instead of the inline expression; the hint line with the History link.
- **`Services/ElectronPostInstallActions.cs`**: `OpenFile` through the Windows shell.
- **`wwwroot/app.css`**: styles for the list, the pills, the badges and the app tag. Existing classes
  are reused where they fit (`panel`, `panel-hint`, `report`, `install-log`, `install-split`,
  `btn-primary`, `btn-secondary`, `btn-small`, `result-ok`, `result-bad`).
- **SDK pin**: the eight `2.6.1` package references in `DiffusionNexus.Installer.Core.csproj` and
  `DiffusionNexus.Installer.Electron.csproj` go to `2.7.0`.
- **`docs/manual-smoke.md`**: a new section for the history (section 9).

## 8. Studio (later, filed as a Studio issue)

Nothing is built in Studio now. When it is:

- Studio references the SDK (2.7.0 or later) and calls `AddDiffusionNexusInstallHistory()`.
- Its Installer Manager page gets a History tab that shows the same records: same rows, same pills,
  same actions, through `InstallHistoryView` and `InstallRunHeadline`, with Studio's own markup.
- When Studio installs or updates software itself, it records its runs through the same `IInstallHistory`
  with the app name "DiffusionNexus Studio". From then on its runs show up in the installer's History
  too, tagged with that name.
- Managing installs is a separate Studio slice.

## 9. Tests and checks

**SDK** (`dotnet test DiffusionNexus.Installer.SDK.Tests --no-build --filter "FullyQualifiedName~History"`),
each on its own temporary folder:

- Begin, append, complete, then list and read: every field and the log text come back.
- A run that never completes: listed as Running while the liveness seam says alive, as DidNotFinish
  when it says gone, with the log written so far.
- The 51st run removes the oldest record's files; a file in the folder that is not a history file is
  still there.
- A folder that cannot be created (its path is an existing file): no exception, a run without id, an
  empty list.
- A log file held open by a reader: appending still works; a record file that cannot be replaced: no
  exception.
- Two history instances on one folder, interleaved: both runs are listed, neither damages the other.
- Ids: a valid one is found; `..\x`, an absolute path, upper-case hex and an empty string give null and
  touch no file.
- A record with an unknown field is read; one with `schema` 2 or broken JSON is skipped and still
  counts for the limit.
- The 20 MB cap: the cap line once, the footer present.
- `InstallHistoryView`: numbers equal row counts for every combination; no app pills for one app; a
  cancelled run is not a problem.
- `InstallRunHeadline`: one case per heading the install screen can show.
- `InstallHistoryPaths` uses the same root name as `CatalogPaths`.

**Installer** (`dotnet test DiffusionNexus.Installer.slnx`):

- `InstallSession`: a successful, a failed, a cancelled and a throwing run each begin one record, pass
  every log line, and complete it with the right outcome; a history whose methods throw does not stop
  the run from ending; without a history the session behaves as before.
- `InstallLogFile` tests pass unchanged.
- The heading tests pass unchanged (the headline move must not change a word). They are spread over
  `Components/InstallStageTests.cs` and `Components/UpdateConfirmTests.cs`.
- bUnit tests for the History page (rows, pill numbers, the two filter groups combined, no app pills
  for one app, disabled Open folder with its reason, empty states) and the run page (facts, last 1000
  lines note, report table, unknown id).
- `TopBar` test for the link; the DI test resolves the session with and without a history; the
  stylesheet test still passes.

**On screen** (BenQ monitor, the test build selected by its exe path), added to `docs/manual-smoke.md`:

- A run that fails before its folder exists is in History with its message, and its log opens.
- The `C:\ComfyUI` case from the issue is in History with its log.
- A successful run writes its install-folder log as before and is in History.
- The installer killed in Task Manager during a run: after a restart the run shows "Did not finish"
  and its log ends where it stopped.
- A hand-made record with another app name makes the app pills appear, and the numbers match the rows.

**Build:** `dotnet build` green with no new warnings in both repos. Before the installer PR is pushed,
one Release build with `-p:UseLocalSDK=false` against the published 2.7.0, because the local SDK
redirect hides a missing package.

## 10. Delivery

1. **SDK issue** (new, repo `Little-God1983/DiffusionNexus.Installer.SDK`): "Install history: record
   runs in a folder both apps share". Branch `feature/<number>-install-history` from `develop`, one PR
   into `develop` with section 7.1 and its tests.
2. **SDK 2.7.0**: the version PR as the repo does it, then the tag `v2.7.0`, which publishes the
   packages.
3. **Installer #51**: branch `feature/51-install-history` from `main` (it exists and holds this
   document), one PR into `main` with sections 7.2 and 7.3. The work starts once 2.7.0 is published
   and begins with the pin to it: the branch's CI runs on every push and uses the packages, so
   building against the local SDK checkout would leave it red until the end.
4. **Issue #51's text** names the folder `%LocalAppData%\DiffusionNexus\Installer\history\` and saves
   only at the end. A comment on the issue points to this document and names what changed (section 11).
5. **Studio issue**: filed now, built later.

The old DiffusionNexus app is not touched. A newer SDK package changes nothing for it, because nothing
records unless the app calls the new API.

## 11. Calls made while writing this

Decisions the owner made: issue #51 as the base; a shared history through the SDK (approach A); the
app shown on every row; filter pills for the app; nothing in the old app; a Studio issue.

Calls made by the author, for the owner to check:

1. **The log is written during the run**, not once at the end as the issue says. Without that, the "Did
   not finish" row would have no log, and that is the case where a log matters most.
2. **The history log is complete**, capped at 20 MB, where the install-folder log stays cut to the
   newest 5000 lines. Its outcome is in a footer instead of the header, because the header is written
   before the outcome is known.
3. **The folder is `ITL-Shared\install-history`**, not the issue's `DiffusionNexus\Installer\history`,
   because the history is shared.
4. **History is a side trip without the top bar**, like Updates and Licences. The mock-up shows the top
   bar on it.
5. **One wording for a missing folder**: "This folder does not exist." The mock-up has two ("never
   created", "no longer exists"); telling them apart would need more stored state for little gain.
6. **The badge shows the headline** (for example "Installation complete") and the message stands next
   to it. The mock-up shows a shortened word in the badge.
7. **Running rows exist** (a run in progress, in this or the other app). The mock-up has none.
8. **The report table is saved**, and a run can be opened on a page of its own. The issue asks only for
   the log and a summary.
9. **The kind of run is saved and shown.** The issue predates the update and models-only flows.
10. **The run page shows the last 1000 log lines**; Open log shows everything.
11. **A hint with a link on the install screen** when the run ends ("This run is in History.").
12. **"All apps"** as the pill's wording, not "All origins".
13. **`OpenFile` has no default implementation** on `IPostInstallActions`.

A reviewer who had not seen the conversation read this document against the code on 2026-12-11 and
found nothing that blocks a plan. Its four small points are worked into section 7 (the footer's outcome
text, `workloadId` and `repositoryPath`, where the history is registered, where the heading tests are).

## 12. Left to the builder

- Exact member signatures, record shapes and file layout inside the two `History` folders, within the
  names and rules of sections 6 and 7.
- How `InstallSession` orders "read the catalog line" and "begin the record", as long as no log line of
  the run is missing from the history log and the record carries the catalog line.
- How Copy log carries a large log to the clipboard. It must work for a 20 MB log; if the page's
  script clipboard cannot carry that, the clipboard is written from the .NET side through Electron.
- The exact CSS, within the mock-up's look and the existing classes.
- Whether the liveness check compares start times through `Process.StartTime` or another way, behind
  the seam.

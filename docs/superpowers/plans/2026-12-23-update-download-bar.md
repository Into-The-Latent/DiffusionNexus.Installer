# A Real Bar For The Downloads On The Updates Page (#93) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task, inline, in one session. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** On the Updates page a running app download and a running catalog download each show a `<progress>` bar, and the Updater log no longer gets a line per percent.

**Architecture:** `UpdaterLog` already holds `Status` and `DownloadPercent` and raises `Changed`; `Home.razor` (the Updates page) already re-renders on it. `MarkProgress` stops writing a log line. The page adds one `<progress>` element to the App row and one after the catalog's progress text; both derive from state the page already reads. The look is the stylesheet's existing global `progress` rule plus two small placement rules.

**Tech Stack:** Blazor Server (.NET 10) in an Electron shell, one hand-written stylesheet, xUnit + bUnit + FluentAssertions + Moq.

**Spec:** `docs/superpowers/specs/2026-12-23-update-download-bar-design.md` (read it first; this plan argues from it).

## Global Constraints

- Repo `E:\Repos\DiffusionNexus.Installer`, branch `feature/93-update-download-bar` (exists, checked out, one commit with the spec and this plan). All work on this branch. No second branch, no PR, no merge: the session that handed this over opens the PR.
- Commit and push after each task. In the same command as every push or `gh` call: `gh auth switch --user Into-The-Latent`. Stage files by name, never `git add -A`. Before each push compare `git diff --numstat origin/main...HEAD` with the same command plus `--ignore-cr-at-eol`; a file whose numbers differ a lot has flipped line endings and must be fixed first.
- The repo root has two solution files: always name `DiffusionNexus.Installer.slnx`. After every change: `dotnet build DiffusionNexus.Installer.slnx` with 0 errors and no warning that Step 0 did not already show. Never run `dotnet test --no-build` after a build that failed. Never edit `global.json`.
- Match the code around you: the long "why" comments in `Home.razor`, `UpdaterLog.cs` and `app.css` are the house style. A comment this change makes false is rewritten, not left.
- No new library, no new file except test code inside the two existing test files, no new pattern.
- Not in this work: a version bump in `Directory.Build.props`, a tag, `Scripts/New-Release.ps1`, `Scripts/Promote-Release.ps1`, any change to the row texts or to other log lines, the top bar, `Welcome.razor`.
- Exact values: the app bar is `<progress class="update-row-bar app-download" max="100">` with `aria-label` `Downloading app v{version}`; the catalog bar is `<progress class="catalog-download" max="100">` with `aria-label` `Catalog update`. A `value` attribute is a whole number written with the invariant culture (the comment at `Components/Wizard/InstallStage.razor:45-48` says why), and is absent, not `0`, when there is no percent yet.
- No visible window may open on this PC at any point (the owner is working on it), and the installer app is not started at all: Task 3 is built so that neither is needed. Never start the Claude program (`claude.exe`, the `claude` command, `claude mcp`). Stop only processes you started, by their id. Do not read, print or change `%LocalAppData%\DiffusionNexus\user_settings.json`.
- Tooling on this PC: a shell command over 6,000 characters or with a double backslash goes into a script file first; use the Read tool on a file before Edit or Write; never Read a file in the same step as the command that creates it.
- If the plan does not fit what you find, stop and report. Do not improvise around it.

## Review Focus

- **A progress tick while the last log line is the "No update available … Last checked at" entry** (a tick with no update found): no line is written, and the next up-to-date answer still rewrites that entry in place instead of adding a line. Test in Task 1.
- **An update is found but no percent has arrived yet:** the bar is in the page without a `value` attribute (indeterminate), never with `value="0"`. Test in Task 2.
- **The download ends in any way** (ready, failed, dropped by a channel switch through `ForgetDownload`): the bar is gone. Test in Task 2.
- **A catalog download that reports more bytes than its total, or no total at all:** the value is `100` in the first case and absent in the second; never above `max`, never `NaN`. Test in Task 2.
- **A narrow window (900 × 650):** the app bar must stay inside the row and not push the status text or the row border. Checked on pictures in Task 3.

---

### Step 0: Baseline

- [ ] Run `dotnet build DiffusionNexus.Installer.slnx` and note the warning count and codes. This is the baseline for "no new warnings".
- [ ] Run `dotnet test DiffusionNexus.Installer.Tests --no-build --filter "FullyQualifiedName~UpdatesPage|FullyQualifiedName~UpdaterLog|FullyQualifiedName~ChannelSwitchSequence|FullyQualifiedName~Stylesheet"` and note the count. Expected: all pass.

---

### Task 1: Progress writes no log line

**Files:**
- Modify: `DiffusionNexus.Installer.Electron/Services/UpdaterLog.cs` (`MarkProgress`, lines 267-285, and the comment on `Write` if it becomes incomplete)
- Test: `DiffusionNexus.Installer.Tests/Services/UpdaterLogTests.cs`

**Interfaces:**
- Produces: `UpdaterLog.MarkProgress(double percent)` keeps its signature. After it: `DownloadPercent` and `Status` as today, `Changed` raised once per new whole percent, `Lines` unchanged.

- [ ] **Step 1: Write the failing tests** in `UpdaterLogTests` (names in the file's snake-case sentence style):
  - After `MarkAvailable("3.0.8")`, `MarkProgress(10)`, `MarkProgress(55)`: `_log.Lines.Should().Equal("Update available: 3.0.8. Downloading...")`.
  - A whole download, `MarkAvailable("3.0.8")`, ticks 0, 13, 50, 100, `MarkUpdateReady("3.0.8")`: `Lines` equals exactly `"Update available: 3.0.8. Downloading..."`, `"Update 3.0.8 downloaded and ready to install."`.
  - `Changed` is still raised: subscribe a counter after `MarkAvailable`; `MarkProgress(10)` gives 1, `MarkProgress(10.2)` (same whole percent) stays 1, `MarkProgress(11)` gives 2.
  - Review Focus 1: `MarkChecking()`, `MarkUpToDate()`, `MarkProgress(5)`, then advance the clock and `MarkUpToDate()` again: `Lines` has exactly 2 entries and the last one carries the later time.
- [ ] **Step 2: Run them** with `dotnet build DiffusionNexus.Installer.slnx` then `dotnet test DiffusionNexus.Installer.Tests --no-build --filter "FullyQualifiedName~UpdaterLogTests"`. Expected: the first, second and fourth fail (a `Downloading... N%` line is in `Lines`); the third passes already.
- [ ] **Step 3: Change `MarkProgress`.** Replace `Append($"Downloading... {whole}%")` so that no line is added: print `[updater] Downloading... {whole}%` with `Console.WriteLine` (the same prefix `Write` uses) and raise `Changed`. Both outside the state lock, as today. Give it a comment that says why the tick is not a log line (#93: the page shows it as a bar) and why it still goes to the console (the reason in `Write`'s comment).
- [ ] **Step 4: Run the whole filter from Step 0.** Expected: all pass. A test in `UpdaterLogTests`, `ChannelSwitchSequenceTests` or `UpdatesPageTests` that counted or listed percent lines is corrected to the new log, not deleted; say which ones in the report.
- [ ] **Step 5: Commit and push** (`fix(updates): a download tick is no longer a log line (#93)`).

---

### Task 2: The two bars

**Files:**
- Modify: `DiffusionNexus.Installer.Electron/Components/Pages/Home.razor` (the App row at lines 112-116, the catalog progress block at lines 188-191, two small members in `@code` beside `AppStatusText` and `ProgressText`)
- Modify: `DiffusionNexus.Installer.Electron/wwwroot/app.css` (beside the `.update-row*` rules at lines 169-198)
- Test: `DiffusionNexus.Installer.Tests/Components/UpdatesPageTests.cs`

**Interfaces:**
- Consumes: `UpdaterLog.Status`, `.DownloadPercent`, `.Version`; `ICatalogUpdateCoordinator.Phase`, `.Progress` (`CatalogDownloadProgress(long BytesReceived, long? TotalBytes)`).
- Produces: `.app-download` and `.catalog-download` elements as fixed under Global Constraints.

- [ ] **Step 1: Write the failing tests** in `UpdatesPageTests`, in the section "the app row, next to the catalog row", using the existing `Register(...)` helper and `_log` / `_catalog` fields as the tests around line 1196 do:
  - A theory over the nine states of `Each_app_state_has_its_own_line`: `.app-download` exists only for `found` and `downloading`; `FindAll(".app-download")` is empty for the other seven.
  - `found`: the element has no `value` attribute (`HasAttribute("value")` is false), `max` is `100`, `aria-label` is `Downloading app v3.0.8`.
  - `downloading` (`MarkProgress(42)`): `value` is `42`.
  - The bar is a child of the App row: its parent has the class `update-row` and also holds `.app-status`.
  - It follows the updater: render, then `MarkAvailable("3.0.8")`, `MarkProgress(10)` → `WaitForAssertion` value `10`; `MarkProgress(60)` → `60`; `MarkUpdateReady("3.0.8")` → the element is gone. One more each for `MarkFailed("offline")` and for `ForgetDownload()` after a running download: gone.
  - The log section after `MarkAvailable("3.0.8")` and `MarkProgress(42)`: the `li` texts of `section.log` equal exactly `"Update available: 3.0.8. Downloading..."`.
  - Catalog, with `_catalog.Phase = CatalogUpdatePhase.Applying` as the tests around line 160 set it up: `Progress = new CatalogDownloadProgress(40, 100)` → `.catalog-download` has `value` `40`, `max` `100`, `aria-label` `Catalog update`; `Progress = null` → no `value` attribute; `new CatalogDownloadProgress(5_000_000, null)` → no `value` attribute; `new CatalogDownloadProgress(150, 100)` → `value` `100`; `new CatalogDownloadProgress(10, 0)` → no `value` attribute. With a phase other than `Applying`: no `.catalog-download` in the page.
  - The existing `.catalog-progress` text assertions stay untouched and green.
- [ ] **Step 2: Run them**: build, then `dotnet test DiffusionNexus.Installer.Tests --no-build --filter "FullyQualifiedName~UpdatesPageTests"`. Expected: the new ones fail because the elements do not exist (the log-section one passes already after Task 1).
- [ ] **Step 3: Add the markup and the two members.** App row: the `<progress>` is the row's fourth child, rendered only while `Log.Status == AppUpdateStatus.Downloading`. Catalog: the `<progress>` follows the `<p class="catalog-progress">` inside the same `@if`. The two values come from two small private members (a string or null each: null leaves the attribute out), the catalog one clamped to 0-100 and formatted `F0`, as `ProgressText` formats its percent. Comments in the house style, with `#93`.
- [ ] **Step 4: Add the CSS** next to the `.update-row*` rules: `.update-row-bar` spans from the second column to the row's end (`grid-column: 2 / -1`) and is centred on its line (`align-self: center`; the row aligns on baselines); `.catalog-download` is a block with a small margin above and below. Nothing else: width, height and colour come from the global `progress` rule.
- [ ] **Step 5: Run the whole filter from Step 0, then the full suite** (`dotnet test DiffusionNexus.Installer.Tests --no-build`). Expected: all pass; the full suite had 1,754 passing before this branch, so it now has 1,754 plus the new tests, and none failing.
- [ ] **Step 6: Commit and push** (`feat(updates): a bar for the app and the catalog download (#93)`).

---

### Task 3: Look at it, and the checklist

**Files:**
- Modify: `docs/manual-smoke.md` (the step that expects "App vB is available. Downloading… NN%", around lines 555-560)
- Create (outside the repo): a static HTML page and PNGs in a new folder `C:\Users\Little God\AppData\Local\Temp\claude\s\444871095459\scratchpad\installer-download-bar\look\`

- [ ] **Step 1: Build a static page** in that folder that links the repo's real stylesheet by `file:///E:/Repos/DiffusionNexus.Installer/DiffusionNexus.Installer.Electron/wwwroot/app.css` and holds the page's real DOM for the two sections (`div.shell > section.catalog` with both `.update-row`s, the `.actions` buttons, the `.catalog-progress` line; and `section.log` with a few lines), copied from what `Home.razor` renders. Four variants chosen by query string: `?s=found` (app bar without value), `?s=44` (app bar 44, status text "App v3.0.16 is available. Downloading… 44%"), `?s=catalog` (catalog line "Downloading… 40%" with its bar at 40, no app bar), `?s=ready` (no bar, "Restart and install" button).
- [ ] **Step 2: Take the pictures** with headless Edge, which opens no window: `msedge.exe --headless=new --disable-gpu --no-first-run --user-data-dir=<a new folder under the scratch folder> --window-size=W,H --virtual-time-budget=3000 --screenshot=<png> "file:///...?s=..."`, each variant at 1300×900 and at 900×650. `--user-data-dir` is required, or no picture is written, and it keeps this away from the owner's own Edge. Run them one after the other; each Edge ends by itself.
- [ ] **Step 3: Read every PNG and check:** the app bar starts at the x of the version text and ends at the row's right edge; it sits under the status text and above the row's bottom border; the Catalog row below is not pushed out of line; the bar is in the accent colour; at 900×650 nothing overlaps or is cut; in `ready` the row is exactly as high as the Catalog row. Fix the CSS until that holds, rebuild, rerun the Stylesheet tests, retake the pictures.
- [ ] **Step 4: Update `docs/manual-smoke.md`:** in the step named above, the expectation gains the bar under the App row while the download runs, that it is gone at "ready to install", and that the Updater log shows "Update available: B. Downloading..." and "Update B downloaded and ready to install." with no percent lines between them. Wording in the file's own style; no other step changes.
- [ ] **Step 5: Build, run the full suite once more, commit and push** (`docs: the download bar in the update smoke step (#93)`; if Step 3 changed the CSS, that goes into a commit of its own first). Then `gh auth switch --user Into-The-Latent; gh run list --branch feature/93-update-download-bar --limit 3` and wait for the run of the last push to finish; report its result.

---

## What to report back

- Per file: what changed and why. The existing tests that had to be corrected, by name.
- The build's warning count against the baseline, and the last lines of the full test run.
- The absolute paths of the PNGs, and what each shows.
- The CI result of the last push.
- Anything the plan did not fit, and any open point.

# No install on close (issue #84) Implementation Plan

> **For agentic workers:** execute this plan task by task, in order, in one session
> (superpowers:executing-plans). Steps use checkbox (`- [ ]`) syntax for tracking. When a step
> cannot be done as written, stop and report instead of improvising.

**Goal:** A downloaded app update is installed only by "Restart and install", never when the
window is closed, and an update that was downloaded on one channel is no longer offered after a
switch to the other channel.

**Architecture:** electron-updater's `autoInstallOnAppQuit` is turned off through the existing
updater seam (`IAppUpdaterShell`) on every check, so it is off before the first download can
finish. `UpdaterLog` gains `ForgetDownload()`, which `AppUpdateChecker` calls when a check runs on
a channel other than the one before. Both changes already exist in DiffusionNexus Studio, whose
updater is a copy of this one; this plan ports them back.

**Tech Stack:** .NET 10, Blazor Server inside ElectronNET.Core 0.5.2, electron-updater 6.8.11,
xUnit + FluentAssertions + bUnit.

**Spec:** GitHub issue Into-The-Latent/DiffusionNexus.Installer#84. Design of the same change in
Studio: `E:\Repos\DiffusionNexus.Studio\docs\superpowers\specs\2026-12-07-app-updater-and-release-button-design.md`,
section "The updater".

## Root cause (established, do not re-investigate)

Read in `DiffusionNexus.Installer.Electron/bin/Release/net10.0/win-x64/publish/app/node_modules/electron-updater/out/`:

- `AppUpdater.js:114` sets `this.autoInstallOnAppQuit = true`. The installer never changes it.
- `BaseUpdater.js:28-37`: when a download finishes, `addQuitHandler()` runs. It registers
  `app.onQuit` unless the flag is already false (`BaseUpdater.js:69-90`). On quit with exit code 0
  the handler calls `install(true, false)`: silent, no restart. It reads the flag again at quit.
- `install()` (`BaseUpdater.js:42-68`) uses `downloadedUpdateHelper.file`. Nothing a later check
  does clears that file: a check that answers "not available" leaves it in place. So a build
  downloaded on Preview is still the file installed on close after a switch back to Stable.
- In this repo `UpdaterLog.Set` keeps `Ready` whatever a later check says. So today, after such a
  switch, "Restart and install" also stays on the page and would install the Preview build. (The
  issue text says the button disappears; the code says it does not. Task 1 records what the page
  really shows.)

## Global Constraints

- Repo `E:\Repos\DiffusionNexus.Installer`, branch `bugfix/84-no-install-on-close` (exists, cut
  from `main`). One PR into `main` delivers the whole issue. Never commit on `main`.
- Commit and push after each task. Before the first push: `gh auth switch --user Into-The-Latent`.
  Never delete a branch. Do not open the PR; the session that handed this over does that.
- Commit messages end with the attribution line the handoff prompt gives, and no other
  attribution line.
- `global.json` pins SDK 10.0.404 with `rollForward: disable`; the machine's own SDK is 10.0.405,
  so plain `dotnet` refuses in this repo. A 10.0.404 SDK is installed at
  `C:\Users\Little God\AppData\Local\Temp\claude\s\918436801630\scratchpad\dotnet-10.0.404`. In
  every shell that runs `dotnet`, put that folder first on `PATH` and set `DOTNET_ROOT` to it.
  Do not edit `global.json`.
- Build and test exactly as CI does, with the SDK packages, not the local SDK checkout:
  `dotnet build DiffusionNexus.Installer.slnx -c Release -p:UseLocalSDK=false` and
  `dotnet test DiffusionNexus.Installer.slnx -c Release --no-build -p:UseLocalSDK=false`.
  No new warnings. A change is not done without a green build.
- No new packages, patterns or folders. Match the code style and the comment style of the files
  touched (comments say why, in full sentences).
- No update deadlock (owner rule): nothing added here may stop a check from running. A failure to
  turn install-on-close off is logged and the check goes on.
- No version bump, no release, no tag, no change to `Scripts/`.
- Tool rules on this PC: a command over 6,000 characters or one containing a double backslash
  goes into a file (Write tool) that the shell then runs; Read a file with the Read tool before
  Edit or Write; never Read a file in the same step as the command that creates it.

## Reference implementation

Studio's copies are the pattern. Port them; do not redesign. Where this plan and Studio differ,
this plan wins.

| Installer file | Studio file to port from |
|---|---|
| `DiffusionNexus.Installer.Electron/Services/IAppUpdaterShell.cs` | `E:\Repos\DiffusionNexus.Studio\src\DiffusionNexus.Studio.Electron\Updates\IAppUpdaterShell.cs` |
| `DiffusionNexus.Installer.Electron/Services/AppUpdateChecker.cs` | `...\Updates\AppUpdateChecker.cs` |
| `DiffusionNexus.Installer.Electron/Services/UpdaterLog.cs` | `...\Updates\UpdaterLog.cs` |
| `DiffusionNexus.Installer.Tests/Support/FakeAppUpdaterShell.cs` | `E:\Repos\DiffusionNexus.Studio\tests\DiffusionNexus.Studio.Electron.Tests\Support\FakeAppUpdaterShell.cs` |
| `DiffusionNexus.Installer.Tests/Services/AppUpdateCheckerTests.cs` | `...\Tests\Updates\AppUpdateCheckerTests.cs` |
| `DiffusionNexus.Installer.Tests/Services/UpdaterLogTests.cs` | `...\Tests\Updates\UpdaterLogTests.cs` |
| `DiffusionNexus.Installer.Tests/Services/ChannelSwitchSequenceTests.cs` (new) | `...\Tests\Updates\ChannelSwitchSequenceTests.cs` |
| `DiffusionNexus.Installer.Tests/Components/UpdatesPageTests.cs` | `...\Tests\Components\UpdatesPageTests.cs` (one test) |

Differences that stay as they are in the installer:

- The channel comes from `ICatalogUpdateCoordinator.ResolveChannelAsync()` and is a
  `CatalogChannel`; tests use `StubCatalogUpdateCoordinator`. Studio's `IUpdateChannelService`,
  `UpdateChannel` and `FakeUpdateChannelService` do not exist here.
- Without a shipped `app-update.yml` the installer still sends the check
  (`MarkNotInstalledBuild()` and go on). Studio returns early. Keep the installer's behaviour and
  its test `Without_a_shipped_config_it_says_the_build_is_not_installed`.
- Test versions and repo names stay the installer's (`DiffusionNexus.Installer`).

## Review Focus

1. A Preview download still running when the user switches to Stable and it finishes later: it
   must not come back as "Restart and install". (Task 3, `A_late_ready_for_the_forgotten_version_is_not_offered`
   and the sequence tests.)
2. The first check of a session must not forget anything: an update found by the startup check
   stays on offer. (Task 3, `The_first_check_does_not_forget_a_download`.)
3. A re-check on the same channel ("Check for updates" pressed again) keeps a ready update on
   offer. (Task 3, `A_check_on_the_same_channel_keeps_the_download`.)
4. Turning install-on-close off fails (bridge socket gone): the check still runs and the log says
   so. (Task 2, `A_failure_to_turn_off_install_on_quit_is_logged_and_the_check_still_runs`.)
5. With install-on-close off, "Restart and install" must still install. No unit test can show
   that; Task 5 run R3 does.

---

### Task 1: Confirm the behaviour on a packaged build, before any code change

The issue asks for this first. It decides nothing in Tasks 2-4 (the owner wants the fix either
way); it produces the evidence for the PR. Report the result whatever it is.

Real GitHub releases cannot be used: there is no pre-release newer than Stable, and publishing
one is the owner's job. So the packaged app is pointed at a local feed that first offers a newer
version and then stops offering it. For electron-updater that is the same sequence as "Preview
offers a build, Stable does not". The channel radios are **not** clicked in this task or in
Task 5: a channel switch writes settings and catalog folders the owner's installed apps share.

**Files:** nothing in the repo. Everything lives under
`C:\Users\Little God\AppData\Local\Temp\claude\s\918436801630\scratchpad\issue84\` (called
`<rig>` below). Nothing from the rig is committed.

**Safety rules for every live run (owner rules, not optional):**

- The test window goes on the **BenQ** monitor, never the LG. Get the BenQ rectangle as the
  non-primary screen with 16:9 bounds left of `X = 0`, and confirm `BNQ7F05` is connected:
  `Get-CimInstance -Namespace root\wmi WmiMonitorID | % { $_.InstanceName }` and
  `[System.Windows.Forms.Screen]::AllScreens`. If the BenQ is not connected, stop and report.
  The app creates its window hidden and shows it when ready: poll for the top-level window of
  the launched process and move it with `SetWindowPos` before it is shown.
- Select processes and windows only by the full exe path under `<rig>`, never by name: the owner
  may have their own installer open. Stop only processes you started, by their id.
- No synthetic OS mouse or keyboard input. Drive the page over the Chrome DevTools Protocol:
  start the app with `--remote-debugging-port=<free port>` and use Python Playwright
  (`connect_over_cdp`, installed on this PC). Close the window by posting `WM_CLOSE` to the test
  window's own handle.
- No screen-region screenshots. Evidence is page text read over CDP, files on disk and process
  lists.
- Remove `ELECTRON_RUN_AS_NODE` from the environment of the launch (VS Code sets it; with it
  Electron runs as plain node).
- Set `DIFFUSIONNEXUS_CATALOG_PATH=E:\Repos\DiffusionNexus.Catalog` for the launch, so no catalog
  update check runs against the shared catalog folders.
- Add `--user-data-dir=<rig>\profile-<run>` so the Chromium profile of the installed app is not
  used.
- Do not press Next in any wizard, do not click a channel radio, do not start an install.

- [ ] **Step 1: Build the "before" app.** On the branch with no code change yet:
  `dotnet publish DiffusionNexus.Installer.Electron/DiffusionNexus.Installer.Electron.csproj -c Release --nologo -p:UseLocalSDK=false`.
  Copy `DiffusionNexus.Installer.Electron\bin\Release\net10.0\win-x64\publish\win-unpacked` to
  `<rig>\before`. Note the app version (`Directory.Build.props`), called `V` below.
  Pass: `<rig>\before\Easy Workload Installer.exe` exists.

- [ ] **Step 2: Build the stand-in installer.** A console program `marker.exe`, compiled with
  `C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe` (no project, no dependencies), that
  appends one line `<UTC time> | <its command-line arguments>` to the file named by the
  environment variable `ISSUE84_MARKER_FILE` and exits 0. electron-updater will run it instead of
  a real setup, so nothing is installed anywhere.
  Pass: running it by hand with the variable set writes the line.

- [ ] **Step 3: Build the feed.** Folder `<rig>\feed` with `marker.exe` and two prepared files:
  `latest.newer.yml` (version `99.0.0`) and `latest.same.yml` (version `V`), both in
  electron-builder's format: `version`, `files:` with one entry (`url: marker.exe`, `sha512` as
  base64 of the SHA-512 of `marker.exe`, `size` in bytes), `path: marker.exe`, the same `sha512`,
  and a `releaseDate`. The served file is `latest.yml`, a copy of one of the two. Serve the folder
  on `127.0.0.1:<free port>` (`python -m http.server --bind 127.0.0.1`, started by you, stopped by
  its id at the end).
  Pass: `curl http://127.0.0.1:<port>/latest.yml` returns the file.

- [ ] **Step 4: Point the copy at the feed.** Write
  `<rig>\before\resources\app-update.yml` (plain `dotnet publish` ships none):

  ```yaml
  provider: generic
  url: http://127.0.0.1:<port>
  updaterCacheDirName: itl-issue84-smoke-updater
  ```

  The cache name keeps the download out of the installed app's updater cache
  (`diffusion-nexus-installer-updater`); the download lands in
  `%LocalAppData%\itl-issue84-smoke-updater\pending`.

- [ ] **Step 5: Run R1 on `<rig>\before`.** One script that does, in order, and prints each
  observation:
  1. `latest.yml` := `latest.newer.yml`. Delete the marker file and
     `%LocalAppData%\itl-issue84-smoke-updater` if present.
  2. Launch the exe with the switches and environment above, `ISSUE84_MARKER_FILE` set. Move the
     window to the BenQ.
  3. Over CDP open the updates page (`/updates`) and wait until the page text contains
     "Restart and install" (the startup check finds 99.0.0 and downloads it). Limit 120 s.
     Record the updater log shown on the page.
  4. `latest.yml` := `latest.same.yml`. Click "Check for updates". Wait until the log shows
     "No update available". Record whether "Restart and install" is still on the page and what
     the App row says.
  5. Check the marker file does not exist yet.
  6. Post `WM_CLOSE` to the window. Wait for the process to exit (limit 30 s), then 15 s more.
  7. Record: does the marker file exist, and its content.
  8. Confirm no process with a path under `<rig>` is left. Stop the feed server.

  Expected if the issue is right: the marker file exists after the close and its line contains
  `/S` and `--updated` (electron-updater's silent install on quit). If the marker is not written,
  that is a finding, not a rig failure, provided step 3 and 4 were observed: write it down and go
  on.

- [ ] **Step 6: Record.** Save the script's output to `<rig>\R1-before.txt`. It goes into the
  final report word for word.

If the rig cannot be made to work after a real attempt (about 45 minutes), stop this task, write
down what failed and where, go on with Tasks 2-4 and 6, skip Task 5, and say so in the report.
Do not weaken the safety rules to get it working.

---

### Task 2: Turn install-on-close off on every check

**Files:**
- Modify: `DiffusionNexus.Installer.Electron/Services/IAppUpdaterShell.cs`
- Modify: `DiffusionNexus.Installer.Electron/Services/AppUpdateChecker.cs` (`CheckAsync`)
- Modify: `DiffusionNexus.Installer.Tests/Support/FakeAppUpdaterShell.cs`
- Test: `DiffusionNexus.Installer.Tests/Services/AppUpdateCheckerTests.cs`, and every other test
  that asserts `FakeAppUpdaterShell.Calls` (`Components/UpdatesPageTests.cs`,
  `Components/TopBarTests.cs`, `Components/WelcomePageTests.cs`: find them with a search for
  `allowPrerelease=`)

**Interfaces:**
- Produces: `void IAppUpdaterShell.SetAutoInstallOnAppQuit(bool install)`; the fake records the
  call as `"autoInstallOnAppQuit=False"` in `Calls` and throws `AutoInstallFailure` when that
  property is set (before recording).

Decisions:

- `ElectronAppUpdaterShell.SetAutoInstallOnAppQuit` uses ElectronNET's own public setter,
  `ElectronNET.API.Electron.AutoUpdater.AutoInstallOnAppQuit = install` (checked by reflection on
  0.5.2, 2026-12-11: `CanWrite` and public). No reflection bridge is needed for this one. Say so
  in a comment, as Studio's copy does.
- It is sent on **every** check, inside the turn, after the channel is resolved and before
  `SetAllowPrerelease`. Reason: the updater lives in Electron's main process and keeps what it was
  last told; the startup check is the first check, so the flag is off before any download can
  finish; and electron-updater reads the flag again at quit.
- A throw from it is caught on the spot and logged with
  `Install-on-close could not be turned off ({ex.Message}).` The check goes on.

- [ ] **Step 1: Write the failing tests** in `AppUpdateCheckerTests.cs`, ported from Studio:
  `Install_on_quit_is_turned_off_before_every_check` (two checks, `Calls` equals
  `["autoInstallOnAppQuit=False", "allowPrerelease=False", "check", "autoInstallOnAppQuit=False", "allowPrerelease=False", "check"]`)
  and `A_failure_to_turn_off_install_on_quit_is_logged_and_the_check_still_runs`
  (`AutoInstallFailure = new InvalidOperationException("bridge gone")`; `Calls` equals
  `["allowPrerelease=False", "check"]`; a log line contains
  `Install-on-close could not be turned off (bridge gone)`). Add the member to the interface and
  the fake so the project compiles; leave `CheckAsync` unchanged.
- [ ] **Step 2: Run them, expect FAIL.**
  `dotnet test DiffusionNexus.Installer.Tests -c Release -p:UseLocalSDK=false --filter "FullyQualifiedName~AppUpdateCheckerTests"`
  Expected: the two new tests fail on the `Calls` assertion.
- [ ] **Step 3: Implement** the call in `CheckAsync` and the shell method.
- [ ] **Step 4: Update every existing `Calls` expectation**: each check now starts with
  `"autoInstallOnAppQuit=False"`. Do not loosen an assertion (`Equal` stays `Equal`).
- [ ] **Step 5: Run the updater tests, expect PASS.**
  `dotnet build DiffusionNexus.Installer.slnx -c Release -p:UseLocalSDK=false`, then
  `dotnet test DiffusionNexus.Installer.slnx -c Release --no-build -p:UseLocalSDK=false --filter "FullyQualifiedName~AppUpdateChecker|FullyQualifiedName~UpdatesPage|FullyQualifiedName~TopBar|FullyQualifiedName~WelcomePage|FullyQualifiedName~DependencyInjection"`
  Expected: 0 failed, build without new warnings.
- [ ] **Step 6: Commit and push.**
  `fix(updater): a downloaded update no longer installs when the app is closed (#84)`

---

### Task 3: A channel switch forgets the update downloaded on the old channel

**Files:**
- Modify: `DiffusionNexus.Installer.Electron/Services/UpdaterLog.cs`
- Modify: `DiffusionNexus.Installer.Electron/Services/AppUpdateChecker.cs`
- Test: `DiffusionNexus.Installer.Tests/Services/UpdaterLogTests.cs`,
  `DiffusionNexus.Installer.Tests/Services/AppUpdateCheckerTests.cs`,
  `DiffusionNexus.Installer.Tests/Services/ChannelSwitchSequenceTests.cs` (new),
  `DiffusionNexus.Installer.Tests/Components/UpdatesPageTests.cs`

**Interfaces:**
- Consumes: Task 2's `SetAutoInstallOnAppQuit` (the scripted shell in the sequence tests
  implements it as a no-op).
- Produces: `public void UpdaterLog.ForgetDownload()`.

Decisions (all as in Studio's `UpdaterLog.cs`, which went through three review rounds; port the
logic and its comments unchanged apart from the PR reference, which becomes "Studio PR #2"):

- `ForgetDownload()` starts a new set `_foundSinceSwitch` (versions a check on the current channel
  found since the last switch; `null` until the first switch). If an update was found
  (`Version is not null`, whatever the status), status goes to `NotChecked`, `Version` and
  `DownloadPercent` to null, and the log says
  `Channel switched: the {version} update is no longer offered.` With nothing found it writes no
  line and leaves the status alone.
- `MarkAvailable` adds its version to the set. `MarkProgress` ignores a tick when no version is
  on offer after a switch. `MarkUpdateReady` offers a finished download after a switch only when
  its version is in the set; otherwise it logs
  `A download from the previous channel finished ({version}); it is not offered.`, with
  ` Check for updates again to download {waiting}.` appended and the status reset when a version
  of the new channel was waiting behind it.
- `AppUpdateChecker.CheckAsync`: inside the existing `if (_loggedChannel != channel)` block, call
  `log.ForgetDownload()` first when `_loggedChannel is not null` (a switch, not the first check).
- The page (`Home.razor`) and the top bar need no change: both read `Log.UpdateReady`,
  `Log.UpdateAvailable` and `Log.Status`.
- Comments to bring in line: the comment in `UpdaterLog.Set` ("a channel switch does it by
  itself") now has to say that a re-check on the same channel keeps the update and a channel
  switch drops it through `ForgetDownload`. The class summary of `AppUpdateChecker` gains one
  paragraph: updates install only on "Restart and install" (install-on-close is turned off on
  every check, issue #84), a channel switch forgets a download of the old channel, and
  DiffusionNexus Studio carries a copy of this class
  (`src/DiffusionNexus.Studio.Electron/Updates`), so a fix to one belongs in the other.

- [ ] **Step 1: Write the failing tests.**
  - `UpdaterLogTests.cs`: the nine tests Studio has from `Forget_download_hides_the_ready_update`
    to the end of the file, same names and assertions.
  - `AppUpdateCheckerTests.cs`: `A_channel_switch_between_checks_forgets_the_download`,
    `The_first_check_does_not_forget_a_download`, `A_check_on_the_same_channel_keeps_the_download`.
  - `ChannelSwitchSequenceTests.cs`: all eight tests of Studio's file, with
    `StubCatalogUpdateCoordinator` and `CatalogChannel`. `Not_installed_build_switch_is_quiet`
    keeps its two assertions (status `NotInstalledBuild`, no line containing "no longer offered").
  - `UpdatesPageTests.cs`: `Restart_and_install_disappears_after_a_channel_switch_forgets_the_download`,
    written against this repo's page fixture: an update is ready, the button is rendered, the
    channel changes and a check runs, the button is gone.
  Add an empty `ForgetDownload()` so the project compiles.
- [ ] **Step 2: Run them, expect FAIL** on assertions (not on compile errors):
  `--filter "FullyQualifiedName~UpdaterLogTests|FullyQualifiedName~AppUpdateCheckerTests|FullyQualifiedName~ChannelSwitchSequenceTests|FullyQualifiedName~UpdatesPageTests"`
- [ ] **Step 3: Implement** `ForgetDownload` and the changes to `MarkAvailable`, `MarkProgress`,
  `MarkUpdateReady` and `CheckAsync`; update the comments named above.
- [ ] **Step 4: Run the same filter, expect PASS.** Then the whole suite once:
  `dotnet test DiffusionNexus.Installer.slnx -c Release --no-build -p:UseLocalSDK=false` after a
  build. Expected: 0 failed. (If
  `CatalogUpdateCoordinatorTests` or another test unrelated to the updater fails, run it again
  alone; report a flaky one, do not fix it here.)
- [ ] **Step 5: Commit and push.**
  `fix(updater): a channel switch no longer offers the update downloaded on the old channel (#84)`

---

### Task 4: Manual smoke steps

**Files:**
- Modify: `docs/manual-smoke.md`, section "8. App updates on the Preview channel"

Add two steps after step 9, numbered 10 and 11, in the document's style (action, then
**Expect:**):

- 10: with `B` downloaded and "Restart and install" showing, close the window instead of pressing
  it, and start the app again. **Expect:** the app is still `A`; `B` is offered again; it installs
  only on "Restart and install" (issue #84).
- 11: on Preview with `B` ready, switch to Stable on `/updates`. **Expect:** "Restart and
  install" and the top bar's "Update Available" go; the log says "Channel switched: the B update
  is no longer offered."; after closing and starting again the app is still `A`. Switching back
  to Preview offers `B` again.

- [ ] **Step 1: Write the two steps.**
- [ ] **Step 2: Commit and push.** `docs(smoke): closing does not install, a switch drops the old channel's update (#84)`

---

### Task 5: Confirm the fix on a packaged build

Same rig and safety rules as Task 1. Skip if Task 1 ended with the rig not working.

- [ ] **Step 1: Build the "after" app** from the branch head (same publish command), copy
  `win-unpacked` to `<rig>\after`, write the same `app-update.yml` into `<rig>\after\resources`.
- [ ] **Step 2: Run R2**: the R1 script against `<rig>\after`, unchanged.
  Pass: after the close the marker file does **not** exist; the process is gone; the downloaded
  `marker.exe` is still in `%LocalAppData%\itl-issue84-smoke-updater\pending` (downloaded, not
  run). Save the output to `<rig>\R2-after.txt`.
- [ ] **Step 3: Run R3** on `<rig>\after`: steps 1-3 of R1, then click "Restart and install" over
  CDP instead of re-checking and closing. Wait for the process to exit (limit 30 s), then 15 s.
  Pass: the marker file exists and its line contains `--updated` and `--force-run` and no `/S`
  (`NsisUpdater.js:107-113`). Because the
  stand-in is not an installer, nothing restarts; that is expected. Save the output to
  `<rig>\R3-after-button.txt`.
- [ ] **Step 4: Clean up.** Stop the feed server by its id, delete
  `%LocalAppData%\itl-issue84-smoke-updater`, confirm no process with a path under `<rig>` runs.
  Leave `<rig>` in place.

If R2 writes the marker or R3 does not, stop and report with the outputs. Do not change the fix
on your own.

---

### Task 6: Final verification

- [ ] **Step 1:** `git status` is clean; `git diff --numstat main...HEAD` and
  `git diff --numstat -w main...HEAD` show the same files and counts (no line-ending flips).
- [ ] **Step 2:** `dotnet build DiffusionNexus.Installer.slnx -c Release -p:UseLocalSDK=false`:
  0 errors, no warning that `main` does not have.
- [ ] **Step 3:** `dotnet test DiffusionNexus.Installer.slnx -c Release --no-build -p:UseLocalSDK=false`:
  0 failed. Keep the summary line.
- [ ] **Step 4:** everything is pushed (`git status -sb` shows no "ahead").

## Out of scope

- Version bump, release, tag, anything in `Scripts/`.
- Studio's repo (its comment "Two additions ..." in `AppUpdateChecker.cs` becomes outdated by
  this PR; the handing-over session tells the owner).
- Deleting electron-updater's cached download after a switch. With install-on-close off and the
  button gone it is never run; electron-updater replaces it at the next download.
- The installer's check-anyway behaviour for builds without `app-update.yml`.
- `global.json` and the SDK pin.

## Report back

1. Per task: done, skipped or stopped, with the reason.
2. Changes per file, one line each.
3. The outputs `R1-before.txt`, `R2-after.txt`, `R3-after-button.txt` in full, and for R1 the
   plain answer to: does a downloaded update install on close after a later check said "up to
   date", and was "Restart and install" still on the page at that point.
4. The final build and test summary lines.
5. Commits (hash and subject) and the pushed branch.
6. Open points and anything that did not go as the plan said.

---

## Review round 1 (2026-12-11): rulings and fix tasks

A fresh review of PR #85 found no defect the change adds that a user is likely to hit, and three
smaller points. Each was checked against the code. All three are fixed in this PR.

| # | Finding | Ruling |
|---|---|---|
| 1 | A check that got no answer within the 90 s limit is still running inside electron-updater. After a channel switch, `checkForUpdates()` hands that running check back (`AppUpdater.js:253-260`, "already in progress") and starts none of its own. Its `update-available` then arrives during the new channel's turn, `MarkAvailable` adds the version to the new channel's set, and the old channel's build is offered. Existed before the PR. | Fix (Task 7). |
| 2 | `UpdaterLog` is written from several threads with no lock on its state: ElectronNET 0.5.2 runs every event listener in its own `Task.Run`, and a check runs on yet another thread. `ForgetDownload` can interleave with `MarkUpdateReady`, and the new `HashSet` is not safe for that. | Fix (Task 8). |
| 3 | ElectronNET's `AutoInstallOnAppQuit` setter discards the `Task` its emit returns, so the real shell never throws; the interface comment promises a throw. | Fix the comment only (Task 8). The public setter stays: it is the path that cannot break on a package bump, and with the bridge down no check or download gets through either. The catch in `CheckAsync` and its test stay, as the checker's contract towards any shell. |

Rules from the top of this plan apply unchanged (branch, SDK, `-p:UseLocalSDK=false`, commit and
push per task, attribution line, tool rules). These tasks change `UpdaterLog.cs` beyond Studio's
copy on purpose; Studio is out of scope and the owner is told.

### Task 7: An answer from a check that started before the switch is not offered

**Files:**
- Modify: `DiffusionNexus.Installer.Electron/Services/UpdaterLog.cs`
- Test: `DiffusionNexus.Installer.Tests/Services/UpdaterLogTests.cs`,
  `DiffusionNexus.Installer.Tests/Services/ChannelSwitchSequenceTests.cs`

Decision: electron-updater emits `checking-for-update` only when it really starts a check
(`AppUpdater.js:400-401`), never when it hands back a running one. So after a switch, an
`update-available` counts for the new channel only once a `checking-for-update` has arrived since
the switch.

- New private field `_checkedSinceSwitch` (bool). `ForgetDownload` sets it false; `MarkChecking`
  sets it true.
- `MarkAvailable(version)`: when `_foundSinceSwitch is not null && !_checkedSinceSwitch`, the
  answer belongs to a check the previous channel started. It does not touch `Version`, `Status`,
  `DownloadPercent` or the set. It raises `CheckAnswered` (the turn must still end) and logs
  `A check from the previous channel answered ({version}); it is not offered. Check for updates again.`
- Nothing else changes: the download electron-updater starts for that version is then ignored by
  the existing rules (`MarkProgress` with no version on offer, `MarkUpdateReady` with a version
  not in the set).
- No change before the first switch (`_foundSinceSwitch is null`).

- [ ] **Step 1: Write the failing tests.**
  - `UpdaterLogTests`: `An_answer_from_a_check_started_before_the_switch_is_not_offered`:
    `MarkChecking()` (the old channel's check), `ForgetDownload()`, `MarkAvailable("3.1.0")`,
    `MarkProgress(50)`, `MarkUpdateReady("3.1.0")`. Assert `UpdateAvailable` false at every point
    after the switch, `UpdateReady` false at the end, `Version` null, a line containing
    `A check from the previous channel answered (3.1.0)`, and that `CheckAnswered` was raised by
    the `MarkAvailable`.
  - `UpdaterLogTests`: `After_such_an_answer_a_real_check_on_the_new_channel_is_offered`: the same
    start, then `MarkChecking()`, `MarkAvailable("3.1.0")`, `MarkUpdateReady("3.1.0")`. Assert
    `UpdateReady` true.
  - `ChannelSwitchSequenceTests`:
    `A_check_given_up_on_then_a_switch_does_not_offer_the_old_channels_answer`: a Preview check
    whose scripted answer is `MarkChecking()` only; then a Stable check whose scripted answer is
    `MarkAvailable("3.1.0")` with **no** `MarkChecking()` (electron-updater handed the running
    check back); then `MarkUpdateReady("3.1.0")`. Assert `UpdateReady` false and `UpdateAvailable`
    false.
- [ ] **Step 2: Run them, expect FAIL** on the assertions.
- [ ] **Step 3: Implement.** Existing tests that call `MarkAvailable` after `ForgetDownload`
  without a `MarkChecking()` in between describe a real check on the new channel, so they gain the
  `MarkChecking()` call that a real check sends. Change nothing else in them, and list each one in
  the report.
- [ ] **Step 4: Run** `--filter "FullyQualifiedName~UpdaterLogTests|FullyQualifiedName~AppUpdateCheckerTests|FullyQualifiedName~ChannelSwitchSequenceTests|FullyQualifiedName~UpdatesPageTests"`,
  expect PASS.
- [ ] **Step 5: Commit and push.**
  `fix(updater): review round 1 on #85 -- an answer from a check started before the switch is not offered (#84)`

### Task 8: One lock for the updater state, and an honest comment on the setter

**Files:**
- Modify: `DiffusionNexus.Installer.Electron/Services/UpdaterLog.cs`
- Modify: `DiffusionNexus.Installer.Electron/Services/IAppUpdaterShell.cs` (comments only)

Decisions:

- A second lock, `private readonly Lock _state = new();`, guards `Status`, `Version`,
  `DownloadPercent`, `Error`, `_foundSinceSwitch` and `_checkedSinceSwitch`. `_gate` keeps
  guarding the lines only.
- Every method that writes any of those fields does its reading, deciding and writing inside
  `lock (_state)`, and decides there which line it will log. It raises `CheckAnswered` and
  `Changed` and calls `Append` / `Write` only **after** leaving the lock: no handler and no
  console write ever runs under `_state`. That covers `ForgetDownload`, `Set` (so
  `MarkUnavailable`, `MarkChecking`, `MarkUpToDate`, `MarkCheckFailed`), `MarkNotInstalledBuild`,
  `MarkAvailable`, `MarkProgress`, `MarkUpdateReady`, `MarkFailed`, `MarkCheckFailed`.
- The observable behaviour on one thread does not change: same state after each call, same lines
  in the same order, `CheckAnswered` still before `Changed` wherever it is today. The existing
  tests are the check for that; none of them may change in this task.
- The property getters stay unlocked single reads, with one comment saying so.
- No test for the race itself: it cannot be made deterministic without hooks in the product code.
- Comments: the class remarks say the events "fire on Electron's socket thread". Correct that:
  ElectronNET 0.5.2 runs each listener in a `Task.Run` of its own, so events can overlap each
  other and a check, which is what `_state` is for. In `IAppUpdaterShell`, the summary of
  `SetAutoInstallOnAppQuit` must no longer promise a throw: the real shell sends it as every
  ElectronNET setter does, without waiting for the send, so a lost send is silent there; with the
  bridge down no check or download gets through either; a shell that does throw costs the check
  nothing because `AppUpdateChecker` catches it.

- [ ] **Step 1: Implement** the lock and the comments.
- [ ] **Step 2: Build and run the whole suite:**
  `dotnet build DiffusionNexus.Installer.slnx -c Release -p:UseLocalSDK=false` (no new warnings),
  `dotnet test DiffusionNexus.Installer.slnx -c Release --no-build -p:UseLocalSDK=false`
  (0 failed, and no test file changed in this task).
- [ ] **Step 3: Commit and push.**
  `fix(updater): review round 1 on #85 -- one lock for the updater state, the setter's comment says what it does (#84)`

No live run is needed for Tasks 7 and 8: neither changes what is sent to electron-updater.

---

## Review round 2 (2026-12-11): rulings

A second fresh review found nothing important, and three smaller points. Each was checked against
the code and fixed inline (small edits, tests first).

| # | Finding | Ruling |
|---|---|---|
| 1 | The round-1 rule refused a stale "update available" but still accepted a stale "no update": after a switch, a check handed back from the old channel could make the page say "up to date" for a channel that was never asked. | Fixed: `MarkUpToDate` applies the same rule, ends the turn, leaves the status alone and logs "A check from the previous channel answered (no update available); it does not count for this channel. Check for updates again." A stale error is left as it is: it shows as a failed check, which already asks for a re-check. |
| 2 | The rule trusts "checking" to be handled before the answer of the same check; ElectronNET does not promise that order. | Accepted, and said in the field's comment: the two events are a network round trip apart, and a swap costs one refused answer that "Check for updates" recovers. |
| 3 | `ForgetDownload` ran only when the switch's check got its turn. Behind a check that still runs, "Restart and install" kept offering the old channel's build for up to the answer limit. | Fixed: `Home.razor` `AfterSwitchAsync` forgets at the switch, before it awaits the check. The checker still forgets on its turn, which covers what the running check finds in between. |

---

## Review round 3 (2026-12-11): rulings

A third fresh review found nothing important and two nits. Both fixed inline. This was the last of
the usual three rounds; the small fix commit of this round has not been reviewed.

| # | Finding | Ruling |
|---|---|---|
| 1 | The page's forget at the switch (round 2) also ran when no switch happened: a click on the channel already in effect, or a second click the coordinator refused while that channel stayed. It dropped an update that belongs to the current channel until the following check found it again. | Fixed: `SetChannelAsync` and `ConfirmSwitchAsync` note the channel before the switch, and `AfterSwitchAsync` forgets only when it changed. Test `Choosing_the_channel_already_in_effect_keeps_the_ready_update` fails without it. |
| 2 | Smoke steps 10 and 11 could not pass in the order written: step 5 had promoted `B` and step 6 installed it, so a switch to Stable found `B` again. | Fixed: both steps have their own setup, with a pre-release that is not promoted and the channel chosen on the page. |

# Updates page stays on "Downloading…" (#97): implementation plan

**Issue:** `Into-The-Latent/DiffusionNexus.Installer` #97. One pull request delivers it.

**Goal:** when the update of the current check is already on disk, the Updates page ends on
"App vX is ready to install." with **Restart and install**, whichever of the two updater events is
handled first.

**Why it fails today:** with the version on disk, electron-updater sends `update-available` and
`update-downloaded` almost at the same moment. ElectronNET runs each handler in its own `Task.Run`, so
the order is not kept. `UpdaterLog` relies on that order: when `MarkUpdateReady` runs first,
`MarkAvailable` afterwards sets `Downloading`, and no further event ends it. After a channel switch the
log also says "it is not offered" about a version that is then offered.

**Approach (decided):** port the fix that DiffusionNexus Studio already has for the same class. The
Studio's `UpdaterLog` is a copy of the installer's, and its ticket #112 is this fault. The fix is in
two commits of the repo at `E:\Repos\DiffusionNexus.Studio` (branch `main`):

- `cdb64c2` "fix: #112, the Updates page no longer stays on "Downloading" when the update is on disk"
- `0119442` "fix: #112, review round 1: tests hold every reset, "up to date" writes its state before it ends the check's turn"

Read them with `git -C E:/Repos/DiffusionNexus.Studio show cdb64c2 0119442`. The Studio repo is a
reference only: read it, never change it, never check anything out there.

The reason for porting instead of designing again: that fix went through three review rounds, and the
two classes are meant to stay the same where they do the same thing.

## Files

| File | Change |
|---|---|
| `DiffusionNexus.Installer.Electron/Services/UpdaterLog.cs` | The fix (below) |
| `DiffusionNexus.Installer.Tests/Services/UpdaterLogTests.cs` | The tests of the two Studio commits, adapted |
| `DiffusionNexus.Installer.Tests/Services/ChannelSwitchSequenceTests.cs` | One sequence test, adapted |
| `docs/manual-smoke.md` | One sentence in the app-update section (task 3) |
| `docs/superpowers/plans/2026-12-27-updates-page-stuck-downloading.md` | This plan, committed with task 1 |

Nothing else changes. `Program.cs` keeps its wiring; no page changes: `Home.razor` and `TopBar.razor`
already show every status this fix can set.

## The fix, as decided

Two new fields in `UpdaterLog`, both read and written only under the `_state` lock, with the comments
of the Studio's class (adapt "#112" to "#97, the Studio's #112"):

- `private string? _finishedSinceChecking;` the version whose download was reported finished since the
  last "checking"; null when none was.
- `private bool _awaitingAnswer;` "checking" came and its answer has not.

| Method | What changes |
|---|---|
| `MarkChecking` | Under the lock also: `_finishedSinceChecking = null; _awaitingAnswer = true;` |
| `MarkUpdateReady` | Under the lock first: `_finishedSinceChecking = finished`. In the branch "after a switch, this channel has not found the version": when `_awaitingAnswer` is true, set `Status = Checking`, `Version = null`, `DownloadPercent = null` and write the line `A download finished ({stale}). It is offered only if the running check finds it.` The two existing branches ("...Check for updates again to download {waiting}." and the plain "it is not offered.") stay for the case that no answer is awaited. |
| `MarkAvailable` | Under the lock first: `_awaitingAnswer = false`. When the answer is this channel's and `_finishedSinceChecking == version`: `Status = Ready` and the line `Update available: {version}. It is already downloaded and ready to install.` Otherwise as today (`Downloading`, "Update available: {version}. Downloading..."). |
| `MarkUpToDate` | Under the lock also `_awaitingAnswer = false`. `CheckAnswered` is raised **after** the lock block (today it is the first statement), still before the early return for an answer of the previous channel. Reason: it ends the check's turn, and a check waiting for that turn must not have its own state written over. |
| `MarkFailed`, `MarkCheckFailed` | Under the lock also `_awaitingAnswer = false`. |
| `ForgetDownload` | Under the lock also `_finishedSinceChecking = null; _awaitingAnswer = false;`. Nothing else changes in this method. |

Also take over the Studio's small helper `IsFromPreviousChannel()` (it replaces the two inline
`_foundSinceSwitch is not null && !_checkedSinceSwitch` tests) and update the comment above `_state`
("the four fields about switches and checks below").

### What the installer keeps of its own (do not copy these from the Studio)

- `MarkProgress` writes **no** log line (#93: the page shows a bar). The Studio appends one. Leave the
  installer's method as it is.
- No `ErrorReported` event. That is Studio only.
- `ForgetDownload` keeps its present reset rule (status and version are reset only when an update was
  found). The Studio's later commits `51d6487` and `62e6dae` (its ticket #116) are **out of scope**: the
  installer has the first one already through its own PR #85, and the second one (a switch also drops
  an old "up to date" or "failed") is not part of #97. Do not port it; name it under "open points" in
  the report.
- The installer's comments that name its own pull requests (#85, #68, #93) stay.

## Tasks

### Task 1: the tests, failing first

Depends on: nothing.

Port into `UpdaterLogTests.cs` the tests the two Studio commits added to
`tests/DiffusionNexus.Studio.Electron.Tests/Updates/UpdaterLogTests.cs`, with the same names, adapted
to this test class's set-up and helpers:

- `Downloaded_handled_before_found_after_a_channel_switch_is_offered`
- `Downloaded_handled_before_found_on_a_repeated_check_stays_ready`
- `Found_and_downloaded_handled_at_the_same_time_always_end_ready`
- `A_stale_download_that_finishes_during_the_check_is_not_offered_when_the_check_finds_nothing`
- `A_stale_download_that_finishes_during_the_check_is_not_offered_when_the_check_finds_another_version`
- `A_stale_download_that_finishes_after_the_check_found_another_version_is_refused_at_once`
- `A_stale_download_that_finishes_between_the_switch_and_its_check_is_refused_at_once`
- `A_stale_download_that_finishes_after_the_check_failed_is_refused_at_once` (theory, both failure kinds)
- `A_stale_download_that_finishes_during_a_repeated_check_leaves_the_answer_to_that_check`
- `A_download_finished_before_the_last_check_does_not_make_a_found_version_ready`
- `A_newer_version_found_after_another_finished_still_downloads`
- `An_up_to_date_answer_has_its_state_before_it_ends_the_checks_turn`

And into `ChannelSwitchSequenceTests.cs`:
`Switch_with_the_update_on_disk_offers_it_when_downloaded_is_handled_first`.

Where a Studio test asserts something the installer does differently (a "Downloading... NN%" log line,
`ErrorReported`), assert the installer's behaviour instead and say so in one comment. The issue's three
cases must be among them: swapped order after a channel switch, swapped order on a repeated check
without a switch, and the existing old-channel cases unchanged (the existing tests cover the last one:
do not change their expectations; if one of them has to change, stop and report).

Check: `dotnet build DiffusionNexus.Installer.slnx` is green, and
`dotnet test DiffusionNexus.Installer.slnx --no-build --filter "FullyQualifiedName~UpdaterLog|FullyQualifiedName~ChannelSwitchSequence"`
shows the new swapped-order tests **failing** on `Downloading` and every test that existed before passing.

### Task 2: the fix

Depends on: task 1.

Change `UpdaterLog.cs` as in the table above.

Check: the same filter run is all green. Then the whole suite once:
`dotnet test DiffusionNexus.Installer.slnx --no-build` green (name the count). No new build warning.
Commit tests and fix together with this plan file (one commit; a red commit is not pushed), push.

### Task 3: the smoke text

Depends on: task 2.

In `docs/manual-smoke.md`, in the section that walks through the app update on `/updates` (it holds
"App vB is ready to install." and the step that switches the channel with an update downloaded), add
one expectation in the document's own style: with the update downloaded and both channels offering
that version, switching between Stable and Preview and pressing **Check for updates** several times
always ends on "App vB is ready to install." with **Restart and install**; the App row never stays on
"Downloading…", and the log never says "it is not offered" about the version that is offered. Change
no other step. Commit, push.

### Task 4: the pull request

Depends on: task 3.

Open one pull request into `main`, title in the style of the repo's history, body: what was wrong (two
sentences), the cause, what changed, the tests, "Closes #97". Say plainly in the body that the fix was
not seen on screen: it is proven by the unit tests that call the two events in swapped order, and the
real case (3 of 14 checks on 3.0.18) needs an installed build with a downloaded update. Do not merge.

## Out of scope

- A release, a version bump, any change to `global.json` or to the release scripts.
- The Studio repo.
- The Studio's #116 behaviour for `ForgetDownload` (see above).
- Any page or style change.

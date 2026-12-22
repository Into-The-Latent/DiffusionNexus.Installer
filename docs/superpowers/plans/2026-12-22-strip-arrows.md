# Strip Arrows That Count What Is Hidden (#90) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans to implement this plan task-by-task, inline, in one session. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The two arrows beside the welcome screen's software strip become clearly visible, and a lit arrow shows `+N`, the number of tiles that are not fully on screen on its side.

**Architecture:** `wwwroot/js/jukebox.js` already watches the strip and reports to `Welcome.OnEdgesChanged`. It stops reporting two flags (at start / at end) and reports two counts instead. The page derives everything from the counts: lit or dim, enabled or disabled, the number, the button's name. The look is plain CSS in `wwwroot/app.css`.

**Tech Stack:** Blazor Server (.NET 10) in an Electron shell, one hand-written ES module, one hand-written stylesheet, xUnit + bUnit + FluentAssertions + Moq.

**Spec:** `docs/superpowers/specs/2026-12-22-strip-arrows-design.md` (read it first; this plan argues from it).

## Global Constraints

- Repo `E:\Repos\DiffusionNexus.Installer`, branch `feature/90-strip-arrows-show-hidden` (exists, checked out, one commit with the spec). All work on this branch. No second branch, no PR, no merge: the session that handed this over opens the PR.
- Commit and push after each task. Before each push: `gh auth switch --user Into-The-Latent`, and compare `git diff --numstat origin/main...HEAD` with the same command plus `-w`; a file whose numbers differ a lot has flipped line endings and must be fixed first.
- After every change: `dotnet build DiffusionNexus.Installer.slnx` with 0 errors and no warning that Step 0 did not already show. Never report a task done without it.
- Match the code around you: the long "why" comments in `Welcome.razor`, `jukebox.js` and `app.css` are the house style. A comment that this change makes false is rewritten, not left.
- No new library, no new file except the ones named here, no new pattern.
- The lit / dim rule is one fact: an arrow is lit, enabled and shows `+N` exactly when its count is above zero. Nothing else may decide any of those.
- The arrows' column is 52 px wide in both states, so the strip never moves sideways.
- Exact copy: the number is `+N` (`+1`, `+2`); the button names are `Previous software` / `More software` when dim and `Previous software, N hidden` / `More software, N hidden` when lit.
- No visible window may open on this PC at any point (the owner is working on it). Task 3 is built so that none does. If a step would open one, stop and report.
- Tooling on this PC: a shell command over 6,000 characters or with a double backslash goes into a script file first; use the Read tool on a file before Edit or Write; never Read a file in the same step as the command that creates it.
- If the plan does not fit what you find, stop and report. Do not improvise around it.

## Review Focus

- **A report the script should never send (negative count):** the arrow stays dim and shows no number; `+-1` never reaches the screen. Test in Task 1.
- **The script's property names drift from the record's:** the counts would bind to zero and both arrows stay dim for ever, with every page test green. Test in Task 1.
- **Everything fits after an arrow was lit (window widened):** the number goes away and the arrow dims. Test in Task 1.
- **A display scaled to 125 %:** fractional pixel widths must not turn six whole tiles into "one is cut off". Checked on screen in Task 3.
- **The smallest window (900 × 650):** the lit arrow (92 px) must still sit centred on the 190 px picture and inside the strip's height. Checked on screen in Task 3.

---

### Step 0: Baseline

- [ ] Run `dotnet build DiffusionNexus.Installer.slnx` and note the warning count and codes. This is the baseline for "no new warnings".
- [ ] Run `dotnet test DiffusionNexus.Installer.Tests --no-build --filter "FullyQualifiedName~Welcome|FullyQualifiedName~Jukebox|FullyQualifiedName~Stylesheet"` and note the count. Expected: all pass.

---

### Task 1: The script counts, the page shows the count

**Files:**
- Modify: `DiffusionNexus.Installer.Electron/wwwroot/js/jukebox.js` (`report` at 20-28, `edges` at 80-85, the header comment)
- Modify: `DiffusionNexus.Installer.Electron/Services/JukeboxEdges.cs`
- Modify: `DiffusionNexus.Installer.Electron/Components/Pages/Welcome.razor` (the two buttons at 93-94 and 137-138, the fields at 167-171, the `JSException` catch at 256-271, `OnEdgesChanged` at 278-287)
- Test: `DiffusionNexus.Installer.Tests/Components/WelcomePageTests.cs` (helper at 55-56, tests at 256-335)
- Test: `DiffusionNexus.Installer.Tests/Components/JukeboxScriptTests.cs` (test at 56-66)

**Interfaces:**
- Produces: `public sealed record JukeboxEdges(int HiddenBefore, int HiddenAfter);`
- Produces: the script's report object `{ hiddenBefore, hiddenAfter }`, sent with `owner.invokeMethodAsync('OnEdgesChanged', next)` (the method name does not change).
- Produces for Task 2: the CSS classes `jukebox-arrow` (both buttons, as today) and `jukebox-arrow-count` (the `+N` span, present only in a lit arrow).

- [ ] **Step 1: Change the tests in `WelcomePageTests.cs`**

The helper becomes:

```csharp
private static Task Report(IRenderedComponent<Welcome> cut, int hiddenBefore, int hiddenAfter) =>
    cut.InvokeAsync(() => cut.Instance.OnEdgesChanged(new JukeboxEdges(hiddenBefore, hiddenAfter)));
```

Existing tests, new assertions (keep each test's name and its comment's intent, rewrite the comment where it speaks of "left edge"):

| Test | Report | Must hold |
|---|---|---|
| `The_page_starts_watching_the_strip_once_it_has_cards_to_watch` | none | both arrows have `disabled`; `cut.FindAll(".jukebox-arrow-count")` is empty |
| `Both_arrows_go_dead_when_every_software_already_fits` | `(0, 0)` | both `disabled`, no `.jukebox-arrow-count` |
| `The_arrows_follow_the_strip_even_when_nothing_was_clicked` | `(1, 0)` | arrow 0 enabled, arrow 1 `disabled` |
| `Clicking_an_arrow_pages_the_strip_in_that_direction` (now `async Task`) | `(1, 1)` before clicking | click arrow 1, then arrow 0: the two `step` invocations carry `1` and `-1` in `Arguments[1]`, in that order |

New tests:

```csharp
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
```

- [ ] **Step 2: Change the tests in `JukeboxScriptTests.cs`**

In `Edge_reports_are_sent_only_when_they_change` the guard string becomes
`"last.hiddenBefore === next.hiddenBefore && last.hiddenAfter === next.hiddenAfter"`.

New tests:

```csharp
[Fact]
public void The_script_sends_the_names_the_page_reads()
{
    // Blazor binds the report to JukeboxEdges by property name. A name that drifts binds to zero:
    // both arrows stay dim for ever, and every page test still passes, because they build the
    // record themselves.
    var script = Script();
    foreach (var property in typeof(JukeboxEdges).GetProperties())
    {
        var name = char.ToLowerInvariant(property.Name[0]) + property.Name[1..];
        script.Should().MatchRegex($@"return\s*\{{[^}}]*\b{name}\b[^}}]*\}}", $"the report must carry {name}");
    }
}

[Fact]
public void What_is_hidden_is_counted_from_the_tiles_themselves()
{
    // Scroll position says whether there is more, not how much. The tiles' own rectangles
    // against the track's do, and they are right at any window width and any tile width.
    var script = Script();
    script.Should().Contain("track.children").And.Contain("getBoundingClientRect()");
    script.Should().NotContain("atStart").And.NotContain("atEnd", "the counts replaced the two flags");
}
```

(`JukeboxEdges` needs `using DiffusionNexus.Installer.Electron.Services;` in that file.)

- [ ] **Step 3: Run the tests, see them fail**

Run: `dotnet build DiffusionNexus.Installer.slnx`
Expected: compile errors in the test project on `new JukeboxEdges(int, int)`. That is the failing state.

- [ ] **Step 4: `JukeboxEdges.cs`**

`public sealed record JukeboxEdges(int HiddenBefore, int HiddenAfter);` Rewrite the summary: how many tiles are not fully on screen before the strip's left edge and after its right edge, as counted by `wwwroot/js/jukebox.js`; keep the sentence about property names matching the module's object literal.

- [ ] **Step 5: `jukebox.js`**

Replace `edges(track)` with `hidden(track)`. The rule is the spec's §4.2 and the tests do not pin it, so here it is:

```js
function hidden(track) {
    const box = track.getBoundingClientRect();
    let hiddenBefore = 0;
    let hiddenAfter = 0;

    for (const tile of track.children) {
        const rect = tile.getBoundingClientRect();
        if (rect.left < box.left - 1) hiddenBefore++;
        else if (rect.right > box.right + 1) hiddenAfter++;
    }

    return { hiddenBefore, hiddenAfter };
}
```

`report` calls it and its change guard compares the two counts. Carry the old "a pixel of tolerance" comment over to the two comparisons (fractional layout widths), and say in a comment that a tile the edge cuts off counts, however much of it shows. Update the file's header comment and `observe`'s doc line: the buttons now learn how many tiles lie beyond each edge. `step`, the three observers and the opening `scrollTo` do not change.

- [ ] **Step 6: `Welcome.razor`**

- Fields: `_atStart` / `_atEnd` become `private int _hiddenBefore;` and `private int _hiddenAfter;`. New comment: both are zero, so both arrows are dim, until the script's first report; the page cannot know a number before that, and a click could do nothing before the module has loaded anyway.
- `OnEdgesChanged` stores the two counts, then re-renders as today.
- The `JSException` catch keeps its behaviour: it sets both counts to zero and calls `StateHasChanged()`. Reason to keep it although zero is now the starting state: `observe` can have sent a report before a later call fails. Rewrite its comment to say that.
  > Corrected in review: that reason is wrong. The script reports only from its scroll and observer callbacks, never from inside `observe`, so nothing can have lit an arrow before the catch. The reset and the re-render were removed; the catch only explains why it has nothing to do.
- The two buttons become one fragment, the way `Card` is one fragment (same reason: two copies drift):
  `private RenderFragment Arrow(string name, int hidden, int direction, string chevron)`.
  It renders `<button class="jukebox-arrow" type="button">` with `aria-label` = `name` when `hidden <= 0`, else `$"{name}, {hidden} hidden"`; `disabled` when `hidden <= 0`; `@onclick` calling `StepAsync(direction)`; inside it the chevron and, only when `hidden > 0`, `<span class="jukebox-arrow-count" aria-hidden="true">+@hidden</span>`.
  Calls: `@Arrow("Previous software", _hiddenBefore, -1, "M15 5l-7 7 7 7")` before the track and `@Arrow("More software", _hiddenAfter, 1, "M9 5l7 7-7 7")` after it.
- The chevron is an inline SVG, as `Components/Shared/CommunityLinkIcon.razor` draws its icons:
  `<svg viewBox="0 0 24 24" width="24" height="24" fill="none" stroke="currentColor" stroke-width="3.2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true" focusable="false"><path d="@chevron" /></svg>`. The `&#10094;` / `&#10095;` characters go.

- [ ] **Step 7: Run the tests, see them pass**

Run: `dotnet build DiffusionNexus.Installer.slnx` then `dotnet test DiffusionNexus.Installer.Tests --no-build --filter "FullyQualifiedName~Welcome|FullyQualifiedName~Jukebox"`
Expected: 0 errors, no new warnings; all pass, including `WelcomeScriptFailureTests.Costs_the_arrows_and_nothing_else` unchanged.

- [ ] **Step 8: Commit and push**

`git add` the five files; message `feat(welcome): the strip's arrows count the tiles that are hidden (#90)`.

---

### Task 2: The look

**Files:**
- Modify: `DiffusionNexus.Installer.Electron/wwwroot/app.css` (the `.welcome` comment and `--tile` at 1544-1558, the `.jukebox` and `.jukebox-arrow*` rules at 1633-1694)
- Modify: `docs/manual-smoke.md` (§6, steps 1 and 2a, lines 260-287)
- Modify: `docs/superpowers/specs/2026-09-13-welcome-screen-design.md` (one line under the heading of §12.1)
- Test: `DiffusionNexus.Installer.Tests/Components/StylesheetTests.cs` (assertion at 103, one new test)

**Interfaces:**
- Consumes: the classes `jukebox-arrow` and `jukebox-arrow-count` from Task 1.

- [ ] **Step 1: Change the tests in `StylesheetTests.cs`**

In `the_welcome_screen_fills_the_window_it_is_given` the tile assertion becomes `"--tile: clamp(190px, 14vw, 256px)"`.

New test (same `Regex.Match(css, @"<selector>\s*\{(?<body>[^}]*)\}")` idiom as the tests around it; escape the selectors):

```csharp
[Fact]
public void the_strip_arrows_can_be_seen_and_never_move_the_strip()
{
    var css = File.ReadAllText(Path.Combine(RepoRoot(), "DiffusionNexus.Installer.Electron", "wwwroot", "app.css"));

    // Aligned to the top so each arrow can centre itself on the PICTURE; centring the grid row
    // centres on picture plus text, which hangs the arrow below the middle of what the eye reads.
    var strip = Regex.Match(css, @"\.jukebox\s*\{(?<body>[^}]*)\}").Groups["body"].Value;
    strip.Should().Contain("align-items: start").And.Contain("gap: 14px");

    var arrow = Regex.Match(css, @"\.jukebox-arrow\s*\{(?<body>[^}]*)\}").Groups["body"].Value;
    arrow.Should().Contain("width: 52px").And.Contain("border: 2px solid var(--accent)");
    arrow.Should().Contain("margin-top: calc(var(--tile) / 2 + 3px - var(--arrow-height) / 2)");

    // Dim is quieter, not narrower: a second width here slides the strip sideways every time an
    // end is reached.
    var dim = Regex.Match(css, @"\.jukebox-arrow:disabled\s*\{(?<body>[^}]*)\}").Groups["body"].Value;
    dim.Should().Contain("--arrow-height: 52px").And.Contain("border-color: var(--border)").And.Contain("opacity: 0.35");
    dim.Should().NotContain("width").And.NotContain("display").And.NotContain("visibility");

    Regex.IsMatch(css, @"\.jukebox-arrow:focus-visible\s*\{").Should().BeTrue("a keyboard user has to see which arrow has the focus");
}
```

- [ ] **Step 2: Run them, see them fail**

Run: `dotnet build DiffusionNexus.Installer.slnx` then `dotnet test DiffusionNexus.Installer.Tests --no-build --filter "FullyQualifiedName~Stylesheet"`
Expected: the two tests above fail on the old values; the rest pass.

- [ ] **Step 3: `app.css`**

`.welcome`: `--tile: clamp(190px, 14vw, 256px);`. Rewrite the ceiling arithmetic in its comment with the spec's §4.4 numbers (1800 − 48 − 132 = 1620 px of track; six tiles of 256 px plus their 2 px of border and five 14 px gaps = 1618 px), and replace "shows all six at once ... the arrows have nothing left to do" with the truth: the strip holds seven tiles, a wide window shows six whole ones and the arrow counts the rest.

The strip's rules, with the spec's §4.1 values (this replaces the existing `.jukebox`, `.jukebox-arrow`, `.jukebox-arrow:hover:not(:disabled)` and `.jukebox-arrow:disabled` rules; `.jukebox-track` and everything below it stay):

```css
.jukebox {
    display: grid;
    grid-template-columns: auto minmax(0, 1fr) auto;
    align-items: start;
    gap: 14px;
}

.jukebox-arrow {
    --arrow-height: 92px;
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    gap: 6px;
    box-sizing: border-box;
    width: 52px;
    height: var(--arrow-height);
    margin-top: calc(var(--tile) / 2 + 3px - var(--arrow-height) / 2);
    padding: 0;
    border-radius: 26px;
    border: 2px solid var(--accent);
    background: rgba(31, 184, 166, 0.18);
    color: var(--accent-hover);
    box-shadow: 0 0 0 5px rgba(31, 184, 166, 0.10), 0 6px 18px rgba(0, 0, 0, 0.45);
    cursor: pointer;
}

.jukebox-arrow-count {
    font-size: 16px;
    font-weight: 700;
    line-height: 1;
    color: var(--text);
    font-variant-numeric: tabular-nums;
}

.jukebox-arrow:hover:not(:disabled) {
    background: var(--accent);
    color: #06231f;
}

.jukebox-arrow:hover:not(:disabled) .jukebox-arrow-count {
    color: #06231f;
}

.jukebox-arrow:focus-visible {
    outline: 2px solid var(--accent-hover);
    outline-offset: 3px;
}

.jukebox-arrow:disabled {
    --arrow-height: 52px;
    border-color: var(--border);
    background: transparent;
    color: var(--muted);
    box-shadow: none;
    opacity: 0.35;
    cursor: default;
}
```

Comments to write, in the house style: why the grid aligns to the top and what the 3 px in `margin-top` are (the track's 2 px `padding-block` and the tile's 1 px border; the picture is square and as wide as `--tile`); that lit and dim differ only in height; the existing "arrows in their own columns rather than floated over the track" and "the alternative, hiding the buttons, shifts the strip sideways" comments stay true and stay.

- [ ] **Step 4: The two documents**

`docs/manual-smoke.md` §6: step 1 says six cards and "all six tiles are visible at once and both arrows are dim"; step 2 says "the other five"; step 2a describes `<` and `>` becoming usable. Rewrite them to what is true now: seven tiles (six software and "Update ComfyUI or Download Models"); maximised on a 1080p display six whole tiles show and the right arrow is a teal pill reading `+1`; after one click the left arrow reads `+1` and the right one is a dim circle; wide enough for all seven, both are dim and show no number; with the wheel the numbers follow. Keep every other sentence of those steps.

> Corrected while building: "wide enough for all seven, both are dim" cannot happen. The column stops at 1800 px and seven tiles need 1890 px of track, so with seven tiles one arrow is always lit. The smoke test says that instead; both arrows dim only with six tiles or fewer.

`docs/superpowers/specs/2026-09-13-welcome-screen-design.md`: one line directly under the `### 12.1` heading: `> Revised 2026-12-22: the arrows and the tile ceiling are now as in 2026-12-22-strip-arrows-design.md (#90).`

- [ ] **Step 5: Run the tests, see them pass**

Run: `dotnet build DiffusionNexus.Installer.slnx` then `dotnet test DiffusionNexus.Installer.Tests --no-build --filter "FullyQualifiedName~Welcome|FullyQualifiedName~Jukebox|FullyQualifiedName~Stylesheet"`
Expected: all pass, including `app_css_has_balanced_braces_outside_comments_and_strings`.

- [ ] **Step 6: Commit and push**

Message `feat(welcome): strip arrows that can be seen (#90)`.

---

### Task 3: Look at it, without a window

Nothing in the repo changes in this task unless the check finds a fault. All files it makes go to
`C:\Users\Little God\AppData\Local\Temp\claude\s\444871095459\scratchpad\arrows\check` (create it; the path has a space, quote it).

- [ ] **Step 1: A Release publish**

Run from the repo root: `dotnet publish DiffusionNexus.Installer.Electron -c Release` (allow 15 minutes; it also runs electron-builder with the local, upload-free config). Expected: `DiffusionNexus.Installer.Electron\bin\Release\net10.0\win-x64\publish\bin\DiffusionNexus.Installer.Electron.exe` with a fresh timestamp. It changes no tracked file; check with `git status --short` and report anything it lists.

- [ ] **Step 2: Serve it from a scratch copy**

Copy `publish\bin` to `<check>\rel\resources\bin`. Start `<check>\rel\resources\bin\DiffusionNexus.Installer.Electron.exe` in the background with the environment variable `DIFFUSIONNEXUS_CATALOG_PATH=E:\Repos\DiffusionNexus.Catalog` (the local catalog: no update check, no download) and its output in `<check>\server.log`. In this copy Electron is not found, so no window opens, and the page is served on the port the log names in a "Now listening on" line. Keep the process id.

- [ ] **Step 3: Measure and take pictures**

Write `<check>\check.py` (Python Playwright is installed; launch `chromium` with `channel="msedge", headless=True`; no browser download). For each row: a new context with that viewport and scale, open the served address, wait up to 20 s for `.jukebox-arrow:not([disabled])`, run the measurement, save the screenshot.

| Picture | Viewport | Scale | Then |
|---|---|---|---|
| `wide.png` | 1900 × 900 | 1 | |
| `wide-clicked.png` | 1900 × 900 | 1 | click the second `.jukebox-arrow`, wait until it is disabled |
| `wide-125.png` | 1900 × 900 | 1.25 | |
| `small.png` | 1280 × 720 | 1 | |
| `smallest.png` | 900 × 650 | 1 | |

The measurement runs in the page and does not trust the arrows: it counts, with the rule of Task 1 Step 5, the tiles of `.jukebox-track` that are not fully inside it on each side, and reads from the two `.jukebox-arrow` buttons their trimmed text, `disabled`, `aria-label`, width, and vertical centre, plus the vertical centre of the first `.card-art`. The script prints all of it per picture and fails unless, for both arrows in every picture:

- text is `+N` when the independent count N is above zero and empty when it is zero; `disabled` is true exactly when N is zero; the label ends in `, N hidden` exactly when N is above zero;
- width is 52;
- the arrow's vertical centre is within 1 px of the picture's.

With the seven tiles of the current catalog the expected numbers are: `wide` 0 / 1, `wide-clicked` 1 / 0, `wide-125` 0 / 1, `small` 0 / 2. If the local catalog yields a different number of tiles, the rule above still decides; report the tile count.

- [ ] **Step 4: Stop the server**

Stop the process started in Step 2 by its process id. Never by name: the owner's installed copy may be running.

- [ ] **Step 5: Read the five pictures yourself (Read tool)**

Check with your eyes: the lit arrow is a teal pill with a white number, clearly the loudest thing beside the strip; the dim arrow is a faint circle; no arrow or shadow covers a picture; nothing is cut off at 900 × 650. A fault here is fixed in the code of Task 1 or 2, with its test, then Steps 1 to 5 run again. One round of that is in scope; if it does not settle, stop and report.

- [ ] **Step 6: The whole suite, the way CI builds it**

Run: `dotnet build DiffusionNexus.Installer.slnx -c Release -p:UseLocalSDK=false` then `dotnet test DiffusionNexus.Installer.slnx -c Release --no-build -p:UseLocalSDK=false`
Expected: 0 errors, all tests pass. (CI takes the SDK from NuGet, not from the checkout next door; a local-only build can hide a break.) If the restore fails for sign-in reasons, report it; do not change any NuGet configuration.

- [ ] **Step 7: Commit and push** whatever Step 5 changed. If nothing changed, nothing to commit.

## Out of scope

- Tile sizes that make all seven fit, page dots, a cut-off tile as the hint (spec §2, decided).
- How far a click scrolls (`step` in `jukebox.js`).
- The version number, release notes, a release, the PR, any merge.
- Any other screen, and the SDK repo.

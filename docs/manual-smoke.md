# Manual smoke checklist — Installer 3.x wizard and welcome screen

Automated tests cover the module logic, the gate and the session. These are the things only a
real run can prove. Use a scratch install folder, never a real one.

## 0. Before anything else

1. **Expect:** the welcome screen is *styled* — dark background, teal accents, cards in a grid.
   If it renders as plain serif text on white, static web assets are not being served: check the
   console for `StaticAssetsInvoker` warnings. That failure also kills `blazor.web.js`, so no
   button on any page will respond — the app looks alive but is completely inert.

## 1. Catalog and the workload lists

There is no single gallery of every workload any more. `/` (§6) asks which software; the workload
list lives behind each multi-workload software card, at `/software/{type}`. These steps check that
the catalog reaches those lists correctly.

1. Launch with no catalog installed. Since SDK 2.3.0 (#53) the installed catalog is
   `%LocalAppData%\ITL-Shared\format-1\catalog-stable\` (Preview: `catalog-preview\`), shared with
   the DiffusionNexus app; delete that folder. Deleting the old `%LocalAppData%\DiffusionNexus\catalog`
   alone changes nothing — it is only the source of the one-time copy (§7c), and it is left in place.
   **Expect:** the welcome screen populates from the embedded seed — six software cards, no error,
   no empty state.
2. Click ComfyUI. **Expect:** 16 cards, every one enabled except Config535 — 15 of 16. The catalog
   holds 25 workloads but only 21 target the installer: the four DiffusionNexusCore ones
   (Captioning, Inpainting, Outpainting, Upscaling-Z-Image-Turbo) are ComfyUI-typed and must not
   appear here or anywhere else in the app.
   **Config535 is the exception:** it is disabled with a torch message, not a "Coming soon" one —
   its catalog entry pairs torch 2.8.0 with CUDA 13.0, for which no wheel exists, so the pipeline
   would refuse it before step 1. That is a catalog data fix, not a missing module.
3. Filter by type Video. **Expect:** LTX-2-3-GGUF, LTX-2-3-V1.1-Director-GGUF, MiniMax H3, and
   Wan 2.2 - GGUF appear (all enabled now — LTX-2-3-GGUF, LTX-2-3-V1.1-Director-GGUF, MiniMax H3 and
   Wan 2.2 - GGUF are Content-stage workloads); the Image cards do not.
   The embedded seed carries ACE-Step-1.5 as Audio, **which you only see because step 1 told you to
   delete the installed catalog first, and only until the first update check** — see steps 4 and 5.
   Note that no Audio filter appears on the
   ComfyUI workload screen, and that is correct — the only Audio workload belongs to ACE-Step,
   which is a single-workload software and goes straight to setup. The filter is catalog-derived,
   so an Audio button appears there by itself the day a ComfyUI workload declares it.
4. **The upgrade path. Step 1 can never show you this, because it deletes the catalog first.**
   Leave the catalog the previous steps installed in place — do NOT delete
   `%LocalAppData%\ITL-Shared\format-1\catalog-stable` — and relaunch. Go to ACE-Step.
   **Expect:** ACE-Step-1.5 still reads **Image**, not Audio.

   That is expected, and it is the honest reading of commit `8ad4db6`: the refreshed seed fixes the
   typing **on a cold start with no installed catalog, and only there**. `CatalogLocator` re-seeds
   from the embedded archive only when the embedded `catalogVersion` is strictly greater than the
   installed one, and both are `1`, so `1 > 1` is false and the new seed is never applied to an
   existing install. Anyone who has run a 3.x build before keeps the old snapshot.

5. **And the cold-start fix does not survive an update check either. Check this too.** On the
   machine from step 1 — the one that *did* get ACE-Step-1.5 as Audio — let the app run an update
   check against the stable channel and apply what it offers. Relaunch and look at ACE-Step again.
   **Expect:** it has reverted to `Image`.

   That is not a bug in the update path; it is the seed being ahead of the tag. The embedded seed is
   packed from catalog commit `3847a24`, which is **newer than the `v1` tag** (`8dcff11`), and `v1`
   is what the stable channel actually serves. `CatalogDiff` compares item hashes and is deliberately
   version-agnostic, so the older remote copy still reads as an update and overwrites the newer
   local one.

6. **Do not "fix" either of the two steps above by bumping `catalogVersion` in
   `DiffusionNexus.Installer.Electron/Assets/Catalog/manifest.json`.** On the stable channel that
   number comes from the catalog repo's own git tag (`VERSION=${GITHUB_REF_NAME#v}` in its
   `release.yml`) and the latest stable tag is still `v1`, so a local `2` would be claiming a version
   the remote does not have. Applying a remote v1 stamps `SectionState(remote.CatalogVersion, ...)`,
   writing the installed state back down to `1`; the next launch then sees embedded `2 > 1` and
   re-seeds; the update check offers v1 again. That is a reseed/update ping-pong in which every
   apply undoes the ACE-Step fix, and it is worse than the fix simply not arriving.

   **The real fix is a release action in another repo:** tag `v2` in
   `Into-The-Latent/DiffusionNexus.Catalog` — which publishes the content the seed was already
   packed from — then regenerate the embedded seed with `--version 2`. Note that this is needed not
   only to reach upgraders but to stop the fix being undone on the machines that *did* get it.
   Until then, both steps above are expected to "fail".

   Since #38 the seed is no longer hand-made: `pwsh Scripts/Update-CatalogSeed.ps1` embeds the
   latest stable release, and `New-Release.ps1` (Step 0d, `Scripts/Test-CatalogSeed.ps1`) refuses a
   seed that is not that release, so a build cannot ship the drift described above.
7. **Expect:** the type filter is the only filter on this screen. There is deliberately no software
   filter — the welcome screen already answered which software, so a second control for it would be
   a dead one.
8. Set `DIFFUSIONNEXUS_CATALOG_PATH` to a catalog checkout and relaunch.
   **Expect:** the software cards and the workload lists behind them reflect that checkout.
9. Set `DIFFUSIONNEXUS_CATALOG_PATH` to a folder that does not exist and relaunch.
   **Expect:** the app still starts and falls back to the installed catalog. It must not crash.
10. Navigate to `/updates`. **Expect:** the version/updater screen appears (version string,
   "Check for updates" button, updater log). **Expect:** the version it shows matches the one in
   the top bar exactly — no `+<commit sha>` suffix on either. Press **← Back**.
   **Expect:** the screen `/updates` was opened from returns (the welcome screen, when opened
   from there).

## 2. Wizard stages

1. Pick Fooocus. **Expect:** Location → System → Confirm → Install. No Content screen (VRAM,
   models, workflows) appears.
2. Pick Blanck-ComfyUI. **Expect:** the Install location panel says "Where the software gets
   installed" and, once a folder is typed, a grey "Will be created: <folder>\ComfyUI" line under
   the box. Below it come two separate panels, "Output folder" and "Model folder" (issue #27),
   each with its own switch; with nothing saved both switches are off and neither panel shows a
   box; the output switch's off hint names `<folder>\ComfyUI\output`. Turn "Use my own output
   folder" on. **Expect:** an empty box saying "Choose a folder…" and Browse; Next is disabled and
   "Choose an output folder, or turn off…" shows in red right under the box (not under the
   buttons) until a folder is typed. Type `Renders`. **Expect:** "Enter the full path…". Type
   `D:\Art&Out`. **Expect:** the start-script message. Type `D:\Renders|old`. **Expect:** "A
   Windows folder name cannot contain…". Type `<folder>\ComfyUI\renders`. **Expect:** "This
   folder is inside the ComfyUI install…". In Explorer, right-click a real folder, Copy as path,
   and paste it with its quotes. **Expect:** no message, Next enabled. Type a real folder ending in `\`, press
   Next, cancel the wizard and pick Blanck-ComfyUI again. **Expect:** the output switch is on with
   that folder, without the trailing `\`. Turn it off. **Expect:** the box hides and the hint says
   the folder will be forgotten when you continue. Cancel and pick again: the switch is still on
   (nothing was saved). Turn it off, press Next, cancel, pick again: the switch is off. Turn "Use
   my own model folder" on. **Expect:** a "Choose your model library folder" box right under the
   switch with its red message under it and Next disabled, then a full-width closed "Advanced
   settings · custom model folders" bar. No "saved model folders" checkbox. Type `D:\AI #2\Models`.
   **Expect:** "ComfyUI's model paths file cannot hold a space followed by #…". Type a real
   library folder. **Expect:** the message goes and an "Overwrite an existing
   extra_model_paths.yaml" checkbox shows under the box, outside Advanced. Click the bar.
   **Expect:** it opens with 21 folder-name boxes
   prefilled with ComfyUI's standard names (or your saved custom ones), "Reset to standard", and
   an empty "Additional folders" list with "+ Add folder". Type `MyLoras` into LoRAs, press Next,
   then Back. **Expect:** the closed line now says "custom folders in use". Cancel the wizard and
   pick Blanck-ComfyUI again. **Expect:** LoRAs still reads `MyLoras` (saved on Next). Reset to
   standard and press Next to clean up.
3. Pick AI-Toolkit. **Expect:** the model-library field is present, the output folder field is not.
4. Clear the install folder. **Expect:** Next is disabled and the validation message shows.
   Go back and pick Blanck-ComfyUI again, then Browse to the `ComfyUI` folder of an existing
   install (so the box ends in `\ComfyUI`). **Expect:** "Will be created" names that folder, the
   "already exists and is not empty" message shows, and Next stays disabled. Type `AI`.
   **Expect:** "Enter the full path of the install folder…", no "Will be created" line, and the
   output switch's off hint names no default folder. Type `E:\AI 100%`. **Expect:** "The start
   scripts cannot work in a folder whose path contains & ! % or ^…".
5. Click Browse. **Expect:** a native folder dialog opens. Dismiss it. **Expect:** the field is
   unchanged and nothing crashes.
6. Pick Krea-2-Turbo. **Expect:** after Location comes a Content screen showing ONLY the
   "Graphics card memory" panel with a VRAM dropdown offering exactly 8, 12, 16, 24, 32 GB with
   8 preselected, and below it a closed "Advanced settings · models and workflows" bar whose
   right side reads "N of N models, N of N workflows". Open it. **Expect:** every model ticked
   and grouped by folder, every workflow ticked, and a disk-space line that updates when you untick a model or
   change the tier.
7. Pick Ideogram-4.0. **Expect:** the dropdown offers exactly 24 and 32 GB, 24 preselected.
8. On the Content screen, point the install folder (Back, then edit) at a folder that already
   holds one of the listed models. **Expect:** that row shows "already downloaded".
9. Pick Krea-2-Turbo, type an install folder, press Next, and change the VRAM tier. Open
   **Licenses** from the top bar and press **← Back**. **Expect:** the Content screen again, with
   your tier and your folder (Back to Location) still there (#45). Repeat via **Check for
   Updates** without applying anything: same result. Then cancel the wizard and pick Krea-2-Turbo
   again. **Expect:** a fresh wizard on Location.

**Confirm stage:** the primary button reads "Start installation" (every earlier stage says
"Next").

## 3. A real install

1. Install Fooocus into a scratch folder and let it finish.
   **Expect:** live log streams, the step counter advances, the report table renders, and the
   launcher script and shortcuts exist on disk afterwards.
2. Start again and press Cancel mid-clone.
   **Expect:** the run ends as Cancelled, not Failed, and no bug-report prompt appears.
3. Start an install, then resize/minimise and restore the window several times to force a circuit
   reconnect. **Expect:** the install keeps running and the log continues where it left off.
4. While an install is running, reconnect by navigating away and back to the welcome screen, then
   reopen the same workload's wizard. **Expect:** you return to the install's report stage,
   not the wizard's first screen.
5. Start an install, let it finish, then reconnect to the same workload by navigating away and
   back, then opening the wizard again. **Expect:** the wizard restarts from the first screen,
   not the finished report. The install itself never runs again. This is a known limitation:
   reconnecting after an install has completed returns to the wizard's start, not the result.
6. Install Wan 2.2 - GGUF at tier 8 into a scratch folder — the heaviest case, 10 models and 26
   links. **Expect:** files land under the right `models\...` folders, the report shows no
   unexplained skips, and no row says "Requires more VRAM" for a model you expected.
7. Re-run the same install over that folder after truncating one downloaded Hugging Face model
   file (not the Civitai `Krea 2 Identity Edit` download, whose name only comes from the server)
   to a few bytes. Pick a `.safetensors` or `.gguf` file. **Expect:** pressing Next on Confirm shows
   ONE dialog, "Check the model files already here", with that file under "Incomplete downloads"
   and no box beside it. Continue re-downloads it. Cancel leaves you on Confirm with "Nothing has
   started. Your model files are as they were."
8. Download `https://huggingface.co/Comfy-Org/MOSS-Image/resolve/main/vae/flux2-vae.safetensors`
   into `models\vae` of an install, then run a workload over it that uses the `Comfy-Org/flux2-dev`
   copy, such as Flux-Klein. **Expect:** the file is under "Different copies" with its box unticked,
   and no sizes. Continue keeps it and the install log has a line with both sizes. Run it again
   and tick the box. **Expect:** the file is replaced and is 336,213,556 bytes.
9. Truncate a downloaded `.pth`, such as `4x-UltraSharp.pth`, to a few bytes and run again.
   **Expect:** it's under "Files that can't be checked", ticked, with its sizes. Sizes that would
   round to the same text show as exact bytes.
10. Move a downloaded model into a new subfolder of its folder, such as `models\vae\old\`, cut it
    to a few bytes and run again. **Expect:** it's under "Incomplete downloads". After Continue the
    good copy is in `models\vae\`, the file in `old\` is gone, and its report row says "removed the
    old copy at". Run it once more with two such copies in different subfolders. **Expect:** only
    the one the check found is removed, and the other stays.
11. Downloads over several connections (SDK 2.5.0). Install a workload with a large Hugging Face
    model, such as Krea-2-Turbo, onto an NTFS drive. **Expect:** the install log has "Downloading
    <file> over 8 connections at once." for every model of 64 MB or more, one progress bar per file
    that only moves forward, and a speed near what the line can do. While such a file downloads:
    - press "Skip this file". **Expect:** the file is reported as skipped, the next model starts, and no `.part`
      file is left in the model folder;
    - press Cancel. **Expect:** the install stops as cancelled, not as failed, and no `.part` file
      is left;
    - pull the network cable for about ten seconds. **Expect:** the download carries on by itself
      and the finished file has the size Hugging Face states.

    Then install one large model onto an exFAT or FAT32 drive, such as a USB stick. **Expect:**
    "<file> comes over one connection: this drive can't hold the file in far-apart parts." and a
    complete file.
12. Closing the window during a run (#71). Start "Download models only" for a workload with a
    large model, at 8 GB, into a scratch folder, and close the window (the X) while a file
    downloads. **Expect:** the window stays and asks "A download is running", with "Keep
    downloading" and "Stop and close"; the download goes on behind it.
    - press "Keep downloading". **Expect:** the dialog goes away and the download goes on;
    - close again and press "Stop and close". **Expect:** the dialog says "Stopping…" with its
      buttons off, the window closes within a few seconds, no installer process is left in Task
      Manager, and no `.part` file is left in the scratch folder;
    - start a fresh install or an update and close during it. **Expect:** the same dialog, worded
      "An installation is running" / "Keep installing" or "An update is running" / "Keep updating";
    - close the window during a short run, leave the dialog open and let the run finish by itself. **Expect:** the
      dialog goes away and the window stays, showing the result;
    - minimize the window during a download and close it from the taskbar. **Expect:** the window
      comes back to the front with the dialog;
    - press Ctrl+R during a download. **Expect (intended):** the page does not reload; the same
      close dialog appears instead, and "Keep downloading" leaves the run alone. A reload the page
      starts itself, such as the Reload link of the "An unhandled error has occurred" bar, is
      never held: the page reloads and shows the running download again;
    - after such a reload, once the running download shows again, close the window without
      clicking into it first. **Expect:** the same dialog (seen 2026-12-05: Electron holds the close
      even on a page that never had a click). To start such a reload on purpose: start the
      installer with `--remote-debugging-port=9222`, open `chrome://inspect` in Chrome or Edge
      (it looks on port 9222 by default), inspect the installer page, and run `location.reload()`
      in its console during a download;
    - start the installer again and close it without starting anything, and again after a run has
      ended. **Expect:** it closes at once, with no dialog.
13. A cloned folder is trusted by Git once (SDK 2.6.0). List what Git trusts with
    `git config --global --includes --get-all safe.directory` (the same list the installer reads),
    and pick an install folder whose ComfyUI path is not in it yet. Install a ComfyUI workload into
    that folder. **Expect:** the install log has "Repository added to Git safe.directory", and the
    list has one line more: the ComfyUI folder, with forward slashes. Exception: if the list has a
    `*` line with no empty line after it, Git already trusts every folder, so the log says
    "Repository already in Git safe.directory" and the list stays as it was. Then delete that
    install folder and install into it again, typed exactly as before (same letter case: Git
    compares the folder letter by letter, and another spelling is added as a new line on
    purpose). **Expect:** "Repository already in Git safe.directory", and the list has the same
    number of lines as after the first install.

## 4. Known limitations

Only one install can run at a time. If you open a second workload's wizard while one is running
and walk it through to the Install stage, the first workload's progress and result render under
the second workload's header. Opening the second wizard alone does not cause this — the Location,
System, and Confirm stages all render correctly. The mixing appears only if you reach Install.
The install itself never restarts; the first workload's session continues running in the background.

## 5. Known gap

Launching the packaged Electron exe directly still exits instantly — only the .NET entry point
under `resources/bin` works. This blocks any Start Menu shortcut and must be fixed before a
public 3.x release. Slice 1 is run from a dev build.

## 6. Welcome screen

1. Launch. **Expect:** a top bar with the version on the left and Feedback, Licences,
   Check for Updates on the right (plus Developer tools in a Debug build only); the Into The
   Latent banner as a wide strip, not a 16:9 block; "Easy Workload Installer" in the gradient
   wordmark; seven tiles in **one row** with their pictures (six software cards, and "Update ComfyUI
   or Download Models" directly after ComfyUI); and a "Join the Community" footer
   with YouTube, Patreon and Civitai.
   **Look at the banner crop specifically** — it is cropped from a 16:9 source. The crop was re-cut
   to 3.4:1 with the focus below centre, so the runner's head, the portal ring under it and both
   lines of the wordmark should all be whole.
   **Resize the window from its 900×650 minimum up to maximised** and watch the screen follow:
   the banner, the title and the tiles all scale with it, and the content stays vertically centred
   rather than stacking at the top over a void. The community pills stay on screen throughout
   (the 900×650 minimum shows a few px of scroll for the bottom padding, nothing more).
   **Maximised on a 1080p display, six whole tiles are visible, the right arrow is a teal pill
   reading `+1` and the left arrow is a dim circle without a number.**
   That was the shape of the first attempt's failure — everything pinned to the size that fitted a
   720p window, adrift in a big one — so it is worth looking at deliberately.
2. **Expect:** the ComfyUI card reads "10 workloads" in a Release build (11 in Debug, which also
   offers the "ComfyUI Llama Cpp test" draft); the tile after it reads "For existing ComfyUI
   users"; the other five read "straight to setup". Legacy
   packs never count here — they sit behind the workload screen's switch (step 5a).
   A card whose single workload is blocked would read "1 workload" instead, never "straight to
   setup" — that card has no link behind it at all.
2a. **The strip.** **First: it must open showing ComfyUI whole, at the left-hand end.** A packaged
   build once opened it scrolled to the far end with the first tile sliced in half, and no headless
   render reproduced it — it needs contents that settle after the first layout. Then, still
   maximised, click `>`. **Expect:** it scrolls to the end, smoothly; `<` becomes a teal pill
   reading `+1`, and `>` becomes a dim circle without a number.
   Make the window small. **Expect:** the number on a lit arrow is always the number of tiles that
   are not fully visible on its side, a cut-off tile included (at 1280×720, at the start: `+2`).
   Keep clicking. **Expect:** at the far end `>` dims and stops responding; `<` walks back the same
   way and dims at the start. The strip never moves sideways when an arrow changes shape.
   No window is wide enough for all seven tiles (the column stops growing at 1800 px), so with the
   current catalog one arrow is always lit. With a catalog of six tiles or fewer, a maximised
   window dims both arrows and shows no number — there is nowhere left to go in either direction.
   Also scroll the strip with the mouse wheel over it: it must move even though the arrows were not
   touched, and the numbers must follow.
3. Click a community link. **Expect:** it opens in your normal browser. The installer window must
   NOT navigate to it — if the app itself turns into a web page, that is the bug this was written
   to catch.
4. Click Licences, then come back. Click Check for Updates, then come back. **Expect:** both pages
   still work from the top bar.
5. Click ComfyUI. **Expect:** the Select workload screen, with 10 cards showing their artwork,
   an "All / Image / Video" filter and no software filter. Filter to Video. **Expect:** three
   cards (LTX-2-3-GGUF, the fourth Video pack, is legacy — step 5a). Click "← All software", then pick ComfyUI again. **Expect:** the filter is back on All.
   Now the filter-persistence half: from ComfyUI's screen with Video selected, use the browser/window
   Back and Forward controls (or navigate to `/software/Fooocus` and back to `/software/ComfyUI` by
   hand). **Expect:** re-entering ComfyUI's screen shows All — filter state is per software — and at
   no point does a screen you are already on flash back through "Loading the catalog...". There is no
   manual gesture that re-supplies parameters to the *same* screen (Blazor Server has no resize hook
   and this app registers no resize interop), so that half of the guard is covered by
   `SoftwareWorkloadsPageTests.Keeps_the_chosen_filter_when_the_same_parameters_are_supplied_again`
   rather than by hand.
   Hover a workload card. **Expect:** a tooltip with the catalog's description for that workload —
   the tile has no room for it and this is now the only place in the app it appears.
5a. **Legacy workloads.** On ComfyUI's screen a "Show legacy workloads" switch sits at the right
   end of the filter row, **off**, and no card carries a LEGACY tag. Turn it on. **Expect:** the
   released legacy packs join the end of the grid, each with an amber LEGACY tag — against the
   current stable catalog LTX-2-3-GGUF, LTX2 - GGUF - Legacy and Qwen-Image-Edit-2511 - 2512 -
   Layered (the embedded seed has only the first two). Turn it off. **Expect:** back to the 10.
   The ten current cards keep their order; the legacy ones only follow them. Turn it on again and
   Install a legacy pack. **Expect:** its wizard opens like any other ComfyUI pack's, its own
   artwork and version in the hero, and the amber LEGACY chip beside its VRAM chip. The chip is
   still there on Confirm, where the hero shrinks. Go back to `/` and pick ComfyUI again.
   **Expect:** the switch is off again — it is never remembered. The legacy packs that are also
   drafts (Blanck-ComfyUI, Config535, Qwen-Image-Edit-2511 - Deprecated) never appear in a Release
   build, switch or not.
6. Click Fooocus. **Expect:** the wizard opens directly — no workload screen — and its first stage
   opens with the hero: the same tile artwork at size, "Fooocus" beside it, the catalog's
   description under that with **bold** actually bold and the bullets as bullets (no stray `**` or
   `-` characters anywhere), and the install-location box below it, all without scrolling.
   Press Next. **Expect:** the hero is gone from every later stage.
   Now go back to `/` and click **Automatic 1111**. **Expect:** the same hero, with the heading
   "Stable Diffusion web UI" and a small teal "AUTOMATIC 1111" above it — that line is what ties
   the screen back to the tile you clicked, and it appears only when the two names differ (Fooocus
   has no such line).
   Finally click **ComfyUI** and open any workload from its list. **Expect:** no hero — that screen
   already showed you the card, its artwork and its description.
7. Navigate to `/software/Nonsense` by hand. **Expect:** "That software is not in the catalog"
   and a link back, not an error page.
8. Click Feedback, send a report with a summary and details. **Expect:** a GitHub issue URL comes
   back. Check the issue exists in the Feedback repo and is labelled as coming from the installer.
9. Disconnect from the network and click Feedback again. **Expect:** the dialog stays open, shows
   the failure reason, and your typed text is still there.

## 7. Catalog updates and the Preview channel

The catalog editor (Tools repo) has two publish actions. **Preview** commits and pushes to
`main`; the catalog repo's CI repoints the `preview` pre-release within about a minute.
**Release** tags `vN`; CI creates the stable release GitHub serves as "Latest" (the redirect
can lag a minute after the release appears). Stable is what users follow.

1. In the editor, change one workload's description and press **Preview**. Wait until
   `https://github.com/Into-The-Latent/DiffusionNexus.Catalog/releases/tag/preview` shows the
   new commit hash in its title.
2. Launch a Debug build with `DIFFUSIONNEXUS_CATALOG_CHANNEL=preview` set for the process.
   **Expect:** within a few seconds the top bar's "Check for Updates" turns into a filled accent
   button reading **Update Available** (hover: "Catalog update available") and the welcome screen shows "A catalog update is available: 1 workload and
   0 workflows changed. Review and apply".
3. Open `/updates`. **Expect:** the Update channel panel has Preview checked, both radios
   disabled, and "Set by DIFFUSIONNEXUS_CATALOG_CHANNEL for this run"; the Catalog row reads
   "vN (Stable), applied <date>" and "Catalog vN+1 is available on Preview.", one
   Updated row naming the workload you edited with its version text — the same row the editor's
   Release dialog would show — and an **Apply catalog update** button.
4. Press Apply. **Expect:** "Downloading… NN%" ticking, then "Catalog updated to vN+1." and no
   link after it (#32); the top bar is back to "Check for Updates" and the welcome
   notice is gone. Press **← Back**. **Expect:** the welcome screen — an apply sends Back home
   (#32) — unless `/updates` was opened from a finished install's report, which Back returns to.
   Open the workload. **Expect:** the edited description.
5. Quit. Launch again **without** the variable. **Expect:** `/updates` has Stable checked and the
   Catalog row says vN (Stable): each channel has its own folder (§7c), so the app reads the Stable
   one again and the Preview content stays in `catalog-preview\`. The check says "The catalog is up
   to date." (or offers Stable's newer content if there is any).
6. In a **Release** build open `/updates` (Developer tools no longer has a channel panel).
   **Expect:** an Update channel panel with Stable and Preview radios; the saved one is checked.
   Pick the other. **Expect:** the radios grey out while the new channel is previewed, then the
   switch goes ahead or asks first (section 7a), and the App and Catalog rows update without
   pressing anything. Quit and relaunch. **Expect:** the choice stuck. With the environment
   variable set, the radios are disabled and the hint says so.
   Then make `%LocalAppData%\DiffusionNexus\user_settings.json` read-only and pick the other channel.
   **Expect:** "The channel could not be saved: …" and the dot jumps back to the channel still
   in effect (not provable in bUnit — the browser keeps its own checked state). Clear the
   read-only flag afterwards. While a check runs (press **Check for updates** on `/updates`,
   switch back quickly) the radios are disabled.
7. Editor: press **Release**, confirm. About a minute later launch on Stable. **Expect:** the
   same update offered and applied.
8. Start an install of any workload, then open `/updates` while it runs with an update pending.
   **Expect:** no Apply button, instead "It can be applied once <workload> has finished." Let the
   install finish. **Expect:** the button appears without leaving the page.
9. Disconnect the network and press Check for updates. **Expect:** "The catalog check failed:
   …" on `/updates`, nothing on the welcome screen, and the top bar still says "Check for Updates".
10. Run with `DIFFUSIONNEXUS_CATALOG_PATH` pointing at a catalog checkout. **Expect:** "Update
    check skipped: a local catalog override is active at <path>." and no Apply button.

## 7a. Switching channels (#39, #56)

A switch never moves a catalog's version by itself. A channel with a folder is read and checked, and a
newer release is offered as at startup. A channel with no catalog on this PC asks before it downloads.

Needs content on both sides: Preview ahead of Stable with at least one workload or workflow that
Stable does not have or has in another version (publish one with the editor's **Preview** and
do not Release it). A Release build, no `DIFFUSIONNEXUS_CATALOG_CHANNEL`, no catalog override.

1. Follow Preview and apply its update, so the Catalog row on `/updates` reads "vP (Preview)".
2. Pick **Stable**. **Expect:** "Checking the catalog…" with the radios greyed (it compares two local
   folders and, when Stable's lacks or changes something, asks for Stable's manifest: usually a moment,
   on a bad connection up to the manifest timeout), then under the
   radios: "Stable is at vS. Switching removes **<name>** and changes N workflows. Software you
   have already installed is not affected." (only the parts that apply), the change list below
   it, and **Switch to Stable** / **Keep Preview**. The Stable dot is set, both radios and Check
   for updates are disabled, and the Catalog row says "Switching to Stable waits for your answer
   above." `%LocalAppData%\DiffusionNexus\user_settings.json` still says Preview.
3. Press **Keep Preview**. **Expect:** the warning goes, the Preview dot comes back, the radios
   work again, and the settings file and Catalog row are unchanged.
   Under Removed and Updated the list names what `catalog-stable\` lacks or has in another version or
   with other content, and Stable's release does not bring back, as the release has it; the version is
   the release's (#86, step 4a). Under Added it names what `catalog-stable\` holds and Preview does not.
   Offline the version and the whole list describe `catalog-stable\` alone.
4. Pick Stable again and press **Switch to Stable**. **Expect:** the settings file says Stable, no
   download, and `%LocalAppData%\ITL-Shared\format-1\catalog-stable\` unchanged. The Catalog row reads
   "vS (Stable)", then "The catalog is up to date.", or "Catalog vR is available on Stable." with
   **Apply catalog update** when Stable's release is newer and changes an installer workload.
   `catalog-preview\` beside it still holds vP. A workload the warning named as removed is gone from
   the gallery; a copy of it you installed earlier is untouched on disk.
4a. A Stable folder behind its release (#86). Follow Preview with `catalog-stable\` one release behind:
   switch to Preview before an editor **Release**, apply Preview's update, then Release, so that Stable's
   release has what Preview has and `catalog-stable\` does not. Pick **Stable**. **Expect:** no question
   about the workloads and workflows the Release added: the switch happens at once, the Catalog row
   reads the old "vS (Stable)", and "Catalog vR is available on Stable." lists them under Added with
   **Apply catalog update** (or they are applied when "Apply catalog updates automatically" is on).
   Nothing was downloaded by the switch itself. Only an entry that Stable's release lacks too, or has
   other than Preview has it, still asks, and then the question says "Stable is at vR."
5. Disconnect the network and pick Preview. **Expect:** a warning if the switch removes or changes
   something (it needs no network; additions alone ask nothing); answer **Switch to Preview**. Then
   "The catalog check failed: …", and the Catalog row
   reads "vP (Preview)": the Preview folder from step 1 is read again, nothing is downloaded, and there
   is no "still from" line. The radios and **Check for updates** stay usable although the app check
   failed too.
   Now the folder that does not exist yet: still offline, pick Stable (answer **Switch to Stable** if
   asked), quit, delete `catalog-preview\`, launch on Stable and pick Preview. **Expect:** no question,
   since offline there is nothing to download; "The catalog check failed: …" and "You follow Preview.
   The installed catalog is still from Stable (vE)." with **Retry**, vE being the embedded
   catalog's version — the SDK seeded the new folder from it. Relaunch (still offline). **Expect:**
   Preview is still checked (the choice was saved) and, once the startup check has failed, the same
   "still from" line: it is read from that folder's `catalog-state.json`, not remembered.
   Reconnect and press **Retry**. **Expect:** "Catalog vP is available on Preview." with **Apply
   catalog update** (the Retry button gives way to it) and the rows for installer workloads — the
   list may be empty when only the app's workloads differ from the seed; Apply is offered anyway,
   because it completes the switch. Apply, and the "still from" line goes.
6. Right after an editor **Release** (both channels serve the same content), apply it on each channel
   so that both folders hold it, then switch channels. **Expect:** no warning, "The catalog is up to
   date.", and the choice saved.
   `catalog_channel_confirmations.json` next to `user_settings.json` names the new channel.
   Disconnect the network and relaunch. **Expect:** the startup check fails, and there is no
   "still from" line. The case the confirmation is for, an embedded seed stamped with another channel,
   is covered by `A_folder_holding_the_embedded_seed_is_confirmed_by_the_check_after_the_switch`.
7. Quit, delete `catalog-preview\`, launch on Stable. Start an install, open `/updates` while it runs
   and pick Preview, whose release changes an installer workload (answer Switch if asked). **Expect:**
   the choice saved, no download, "It can be applied once <workload> has finished." and the "still
   from" line. Let the install finish. **Expect:** Apply appears without leaving the page, and nothing
   downloads until it is pressed, even with **Apply catalog updates automatically** on.
8. Start any install. **Expect:** the first log line and the first row of the result table read
   "Catalog vS (Stable, <first 7 of the commit in catalog-state.json>)", and the log file the
   install writes into its folder carries the same line. On a state written before this build
   (no channel per section) it reads "Catalog vN (channel not recorded, …)".
9. Open a workload's wizard, use the top bar to go to `/updates` and switch channels. **Expect:**
   Back leads to the welcome screen, because the wizard was built from the catalog left behind. Open
   the wizard again and install. **Expect:** the report names the channel now followed. Start another
   install, open `/updates` while it runs, and switch back. **Expect:** Back returns to the running
   install, and its report names the catalog it was started on.
10. A channel with no catalog on this PC, online: quit, delete `catalog-preview\`, launch on Stable and
    pick Preview. **Expect:** "Preview has no catalog on this PC yet. Switching downloads catalog vP.
    Software you have already installed is not affected." with the change list, **Switch to Preview**
    and **Keep Stable**. If the release also removes or changes something, a second paragraph says so
    and carries that last sentence. The folder is still missing and the settings file still says Stable, also
    with **Apply catalog updates automatically** on. **Keep Stable** leaves it all that way. Pick
    Preview again and press **Switch to Preview**. **Expect:** "Downloading catalog vP… NN%", then
    "Catalog updated to vP.", and `catalog-preview\` holds vP.
11. With **Apply catalog updates automatically** on and a folder behind its release, switch to that
    channel (answer **Switch** if the switch asks: the setting does not answer that question).
    **Expect:** after the check, the folder catches up without asking again and the page lists what
    changed.
12. With an update offered on the channel you follow, pick the other channel so that a question opens,
    then leave `/updates` by **Back**. **Expect:** the top bar reads **Update Available**. Return to
    `/updates`. **Expect:** no question, the radios on the channel you follow, the update offered, and
    the settings file unchanged. Press **Check for updates**. **Expect:** a check runs.

## 7b. Apply catalog updates automatically (#36)

Needs a catalog update on the channel followed (publish one with the editor's **Preview** and
follow Preview, as in section 7). A Release build, no catalog override.

1. Open `/updates`. **Expect:** under the channel radios, **Apply catalog updates automatically**,
   off, with "A catalog update the installer finds is shown here, and you apply it." Turn it on.
   **Expect:** the hint names the channel and says it applies when the installer starts or you switch
   channel, never during an install;
   nothing is downloaded; `%LocalAppData%\DiffusionNexus\user_settings.json` has
   `"applyCatalogUpdatesAutomatically": true`.
2. Quit and launch. **Expect:** without a click, the log shows "Applying the catalog update
   automatically (setting on)", and `/updates` reads "Catalog updated to vN+1 automatically."
   with the change list under it; the top bar says "Check for Updates". Stay on the welcome
   screen for this launch: while the download runs it reads "A catalog update is being applied.",
   and the tiles change to the new content when it lands, without leaving the screen.
3. Make `catalog.zip` unreachable (disconnect the network after the check, or publish a broken
   archive) and launch with the setting on. **Expect:** "The catalog update failed: … Nothing was
   changed." with **Apply catalog update**, as after a failed manual apply; the gallery still
   lists the old content and any workload can be installed.
4. With the setting on and an update pending, start an install right after launch while the
   download runs. **Expect:** the install starts and runs with the catalog that was installed.
5. Press **Check for updates** and, while it runs, look at the switch. **Expect:** disabled, like
   the radios. Make `user_settings.json` read-only and flip the switch. **Expect:** "The setting
   could not be saved: …" and the switch back where it was. Clear the read-only flag.
6. Turn it off and relaunch with an update pending. **Expect:** today's behaviour: the update
   offered, nothing applied.

## 7c. Shared catalog folders and notices for installer workloads (SDK 2.3.0, #53)

The catalog is shared with the DiffusionNexus app: one folder per channel under
`%LocalAppData%\ITL-Shared\format-1\`, both apps read them, either pulls into them, and each
app announces only changes to its own workloads (`workloadTarget` in the manifest).

1. **The one-time copy.** With `%LocalAppData%\DiffusionNexus\catalog` present (an install on
   SDK 2.0–2.2) and no `ITL-Shared` folder, launch. **Expect:** `ITL-Shared\format-1\catalog-<the
   channel the old state recorded>\` appears with the same `catalog-state.json`, the welcome screen
   shows the same catalog as before, and nothing is downloaded. The old folder is left alone.
2. **Only installer changes are announced.** Follow a channel whose newest release changes only
   the app's workloads (Preview v6 adds the DiffusionNexus editor workloads). Press **Check for
   updates**. **Expect:** the row reads "Catalog v6 has no changes for the installer.", no change
   list, no Apply button. Switch "Apply catalog updates automatically" on and relaunch.
   **Expect:** the startup check applies it anyway ("Catalog v6 applied automatically; no changes for
   the installer.", no list): the folder is shared, so it stays current for the other app.
3. **The switch warning counts installer workloads only.** Turn the setting from step 2 off, since a
   switch with it on brings a folder up to its release. From Stable, pick Preview when Preview
   differs from Stable only in the app's workloads. If `catalog-preview\` exists, **Expect:** no
   question; the Catalog row reads "v6 (Preview)". If it does not, **Expect:** "Preview has no catalog
   on this PC yet. Switching downloads catalog v6." with no warning about removals; press **Switch to
   Preview**, and `catalog-preview\` appears with the same row. Pick Stable. **Expect:** the Stable
   folder is read again, no download.
4. The log (`/updates` → Updater log) shows "Catalog update check: … N workload / M workflow
   changes for the installer, K in the release" and "Following the Stable catalog channel".

## 8. App updates on the Preview channel

The app follows the same channel as the catalog (issue #19). Needs two **installed** copies of
the current release, or one machine run twice: the updater does nothing under `dotnet run`.
Call the installed version `A` and the test version `B` (next patch number).

1. Publish a Preview build: `.\Scripts\New-Release.ps1 -Version B -Notes "smoke" -Prerelease`.
   **Expect:** the release page shows `vB` with a **Pre-release** badge, and `vA` still carries
   **Latest**.
2. Launch the installed app on Stable (no variable, setting untouched). Open `/updates`.
   **Expect:** Stable checked; the App row reads "vA" and "The app is up to date."; the updater
   log says "Following Stable app releases." once (press Check for updates: it is not repeated)
   then "No update available". `vB` is **not** offered.
3. Quit. Launch with `DIFFUSIONNEXUS_CATALOG_CHANNEL=preview` set for the process.
   **Expect:** on the welcome screen, as soon as B is found (before its download finishes), the
   top bar button reads **Update Available** on the accent background (hover: "App update B
   downloading"). On `/updates`, Preview is checked, the App row reads "App vB is available.
   Downloading… NN%" with a bar under it that fills to the same percent (it moves back and forth
   until the first percent arrives), and then "App vB is ready to install." with the bar gone. The
   log says "Following Preview app releases.", "Update available: B. Downloading..." and "Update B
   downloaded and ready to install.", with no percent lines between the last two, and **Restart
   and install** appears. Do not press it yet.
4. Still on that page, nothing should say `latest`, `beta` or `prerelease` anywhere.
5. Promote it: `.\Scripts\Promote-Release.ps1 -Version B`.
   **Expect:** both checks pass ("includes everything on SDK develop", "is the latest stable
   catalog") and it ends with "Promoted vB to Stable".
   Wait a minute (the `releases/latest` redirect lags). Launch the **Stable** copy again.
   **Expect:** `vB` is now offered and downloads. Once it is downloaded, both channels offer it: switch
   between Stable and Preview and press **Check for updates**, several times each. **Expect:** every
   check ends on "App vB is ready to install." with **Restart and install**; the App row never stays on
   "Downloading…", and the log never says "it is not offered" about B (issue #97). End on Stable: the
   radios save the channel, and the later steps take "on Stable" to be this copy without the variable.
6. Press **Restart and install** on either copy. **Expect:** the app comes back as `B`.
7. On the copy that is now `B`, publish nothing new and launch on Preview, then on Stable.
   **Expect:** "No update available" both times -- switching back to Stable never reinstalls
   an older build.
8. `dotnet run` inside Electron (Debug). **Expect:** the App row and the log say "This build is
   not installed, so there is no app update to check for." once, instead of the log stopping at
   "Following Stable app releases." as if the check had hung.
9. The hotfix case (PR #21 review). With an installed copy on `A`: publish pre-release `C`
   (a minor bump, e.g. 3.1.0), **then** a Stable release `B` (next patch), so `B` is the newest
   release but `C` the highest version. Launch on Preview. **Expect:** the log says "A newer
   release was published after vC; checking vC directly." and `C` is offered -- not `B`. The
   download is the full installer (no differential) on this path. Launch a second copy on
   Stable. **Expect:** `B`. Then, in one session of the Preview copy, switch to Stable on
   `/updates` (the switch checks again by itself). **Expect:** the Stable check behaves as in step 2 (the
   updater was pointed back at its own config), not "no update" against `C` alone.
10. Closing does not install (issue #84). Steps 10 and 11 need their own setup, because step 5
    promoted `B` and step 6 installed it: an installed copy and a pre-release newer than it that is
    **not** promoted (publish a fresh one as in step 1), called `P` here. Launch without the
    channel variable (it disables the radios), pick Preview on `/updates` and wait for **Restart
    and install**. Close the window instead of pressing it, and start the app again. **Expect:**
    the app is still the installed version; `P` is offered again; it installs only on **Restart
    and install**.
11. A switch drops the old channel's update (issue #84). Same setup, on Preview with `P` ready:
    switch to Stable on `/updates`. **Expect:** **Restart and install** and the top bar's **Update
    Available** go; the log says "Channel switched: the P update is no longer offered."; after
    closing and starting again the app is still the installed version. Switching back to Preview
    offers `P` again.
12. The App row shows only what is still true (issue #99). Same setup as step 11, with `P` not downloaded
    yet. The order of the updater's events decides three of these, so do each a few times.
    - Disconnect the network and press **Check for updates**. **Expect:** the App row ends on "The app
      check failed: …" every time; it never stays on "Checking the app…".
    - Still offline, switch the channel (answer **Switch** if it asks). **Expect:** the old channel's
      failure goes at once: "Not checked yet." until the new channel's own check says something. If that
      check's error overtakes its "checking", the row stays on "Not checked yet." and the log has the error.
    - Connect again and press **Check for updates** on Preview. Disconnect while `P` downloads. **Expect:**
      once the log says "Updater error", the row reads "The app check failed: …" and does not go back to
      "Downloading… NN%". Connect and press again: the download starts again.
    - Disconnect during the download again and switch to Stable at once, before the error comes.
      **Expect:** an error that comes before Stable's own check has started is in the log as "An error from
      the previous channel's check or download; it does not count for this channel: …", and the row does
      not say "failed" because of it.

## 9. Announcements banner

The banner shows operator messages from `messages.json` in the shared Gist (issue #12), read as
app id `installer`. It needs a row whose `targets` is empty or contains `installer`; dismissals
are remembered in `%LocalAppData%\DiffusionNexus\dismissed_messages.json`, the same file the 1.x
installer writes. Delete that file first for a clean run.

1. With no applicable row in the Gist, launch. **Expect:** no banner, and no empty stripe under
   the top bar on any screen.
2. Add an `info` row for `installer` with a `title`, an https `actionUrl` and `actionLabel`.
   Relaunch. **Expect:** a teal-edged banner under the top bar within a moment of the welcome
   screen painting; it is still there after picking a software and on every wizard stage.
3. Click the action button. **Expect:** it opens in your normal browser; the installer window
   does not navigate.
4. Click the X. **Expect:** the banner goes at once. Relaunch. **Expect:** it stays gone.
5. Set the row to `"severity": "critical", "dismissible": false`, with a new `id`. Relaunch.
   **Expect:** a red-edged banner with no X.
6. With that banner showing, run an install to the two-column install screen. **Expect:** the
   buttons and the community footer are still inside the window, and both columns scroll.
   Shrink the window to its minimum height. **Expect:** the log gets shorter but keeps its
   bottom edge, and "Skip this file" stays visible during a download. With three long rows in
   the Gist, **expect** the banner to stop at about one message tall and scroll.
7. Copy a row in the Gist without changing its `id`, keep another dismissible row beside it, and
   relaunch. **Expect:** the copy does not show; dismissing the other row leaves the screen
   working (this used to end in the "An unhandled error has occurred" bar).
8. Disconnect the network and launch. **Expect:** no banner, no error, no delay to the window.

## 10. Wizard polish: hero for every workload, fixed chrome, versions, Back

1. ComfyUI -> pick **Krea-2-Turbo**. **Expect:** the first stage opens with the workload's own
   thumbnail, "COMFYUI" above the name, a muted `v2.0` on the name itself, an "8–32 GB VRAM"
   chip under it, and the rendered description (bold, bullets) -- above "Install location".
2. Pick a single-workload software (ACE-Step). **Expect:** the hero as before: software logo,
   no version line.
3. On ComfyUI's workload screen. **Expect:** every card shows a muted `vX.Y` on its name --
   wrapping together with the name's last word, never alone on a line; packs with VRAM
   profiles show a "min–max GB VRAM" chip beside the IMAGE/VIDEO badge (one number when
   there is a single tier), packs without show none; Install buttons line up along each row.
4. On any long stage (the Content stage with Advanced open) at the minimum window size, scroll.
   **Expect:** only the middle scrolls, its scrollbar at the window's right edge; the top bar
   and the community footer never move. The welcome screen and the two-column install screen
   look as they did.
5. Start an install, then click **Licences**, then **Back**. **Expect:** the running install,
   log and progress intact -- not the welcome screen. Same via **Check for Updates** and (Debug
   build) **Developer tools**, whose Back is now at the top of the page.
6. From the welcome screen open Licences and go Back. **Expect:** the welcome screen.
   Let an install FINISH (or fail -- cancel one mid-run), and from its report click
   **Licences**, then **Back**. **Expect:** the same report and log, not a new "Install
   location" step. Press **Done**, pick the same workload again. **Expect:** a fresh wizard.
7. Walk a ComfyUI workload through every stage. **Expect:** the hero stays up on Location,
   System and Content; on Confirm it shrinks to a small picture beside the name (no
   description) above "Ready to install"; the Install stage has the plain heading and no hero.

## 11. Download models only (#63, SDK #85)

Use a workload with a small model, such as Krea-2-Turbo with only 4x-UltraSharp ticked, so the runs stay short.

1. Open the welcome screen. **Expect:** exactly one new tile, "Update ComfyUI or Download Models", directly after ComfyUI, with its own picture (the cat with the wrench).
2. Click it. **Expect:** "What do you want to do?" with two cards. "Update existing ComfyUI" says "Coming soon" and can't be clicked. Click "Download models only".
3. **Expect:** "Select workload", with no workload that has no models (no Blank ComfyUI). Each card's button says "Download models". Back leads to the two cards.
4. Pick Krea-2-Turbo. **Expect:** the stages are Location, Content, Confirm, Install, with no System stage. Location shows "Download folder" with an empty box, Next disabled, and "Choose a folder to download into." in red under the hint.
5. Type `AI\models`. **Expect:** "Enter the full path...". Type a new folder that isn't a ComfyUI, such as `E:\Temp\models-a`. **Expect:** Next enabled and a list of subfolders and model names under the switch.
6. Turn "Sort models into subfolders" off. **Expect:** the red "ComfyUI won't find these models..." box, and the list loses its subfolders. Turn it back on and press Next.
7. On Content. **Expect:** the memory panel starts at the workload's highest size (32 GB), and no workflow list. Open Advanced and untick everything except 4x-UltraSharp.
8. On Confirm. **Expect:** "Ready to download", with the download folder and "Subfolders: On". No Python, Software or Shortcuts row. Tick the disclaimer. The button says "Start download".
9. Start it. **Expect:** "Downloading", then "Download complete", the step summary and a row for each model. No "Start app" button. "Open folder" opens the folder.
10. List the folder. **Expect:** `upscale_models\4x-UltraSharp.pth` and nothing else: no script, shortcut, yaml, custom node, workflow or log file.
11. Run steps 4 to 9 again with subfolders off and a new folder. **Expect:** `4x-UltraSharp.pth` directly in the folder and nothing else.
12. Run again into that same folder, subfolders off. **Expect:** the model is marked "already downloaded", and its row says "Model found at", with the file untouched. Then replace the file with a small text file of the same name and run again. **Expect:** no question about wrong sizes, the text file is still there afterwards, and its row says the size differs and it was left as it is.
13. Pick a folder named `ComfyUI`, such as `E:\Temp\ComfyUI`. **Expect:** the files land inside it and nothing lands in `E:\Temp`.
14. Open a fresh ComfyUI wizard from the ComfyUI tile. **Expect:** today's stages and install folder, with its remembered folders unchanged, and the memory panel at the lowest size.
15. Open Licences in the middle of step 7 and go Back. **Expect:** the same wizard with its answers.
16. Start a large model, and click **Cancel download** while it runs. **Expect:** a `.part` file while it runs, then no file of that name afterwards.
17. Start it again and end the installer from Task Manager while it runs, then run the same folder again. **Expect:** only the `.part` is left, the model isn't marked "already downloaded", and the new run replaces the `.part` with the finished file.
18. Untick every model on Content. **Expect:** **Next** is disabled and says to tick at least one model.
18a. Run a model into a folder, cut its `.safetensors` file to a few bytes and run again. **Expect:** no dialog, a line above the progress saying the file "is incomplete, so this run replaces it", gone once the run ends, and the file back at its full size afterwards.

## 12. Update existing ComfyUI and Select multiple (#28, SDK #70)

Use a throwaway ComfyUI: updating changes it, and there is no undo. A clone of ComfyUI with its own venv will do.

1. Open **Update ComfyUI or Download Models**, then **Update existing ComfyUI**. **Expect:** the workload screen with an **Update only** tile first, and no workload without models or workflows.
2. Open **Update only**, and try an empty folder, a portable package and a folder with no venv. **Expect:** each says why, with a **Fresh install** link, and **Next** stays off.
3. Choose the throwaway. **Expect:** what we found (venv under its real name, Python, torch, update script, Manager) and **Next** on. Go on. **Expect:** the checkbox on and locked, and the red warning.
4. Confirm and start. **Expect:** no key press needed; the code on the channel the warning named; `Update-ComfyUI.bat` carries the version marker; `run_nvidia.bat` is byte for byte what it was; the report names the channel; a log file in the ComfyUI folder; `Update complete`.
5. Turn on **Select multiple**. **Expect:** the tile goes, and the memory panel starts at 32 with every card on its largest version.
6. Set 16 and include Ideogram. **Expect:** Ideogram stays on 24 GB with the red note, and is not greyed out. Change another card to 8, then set 24. **Expect:** that card follows the panel again.
7. Continue with two workloads and choose the folder. **Expect:** Content has no memory panel. Untick **Update ComfyUI**. **Expect:** the calm message, and a red note naming the workloads that need a newer torch, with versions.
8. Go on to Confirm. **Expect:** each workload's version, `ComfyUI: stays on its current version`, the note again, and **Start update** off until both boxes are ticked.
9. Go back to Location and choose another ComfyUI. **Expect:** the output and model panels fill in from that one, the ticks in the model list stay, and the torch note follows the new install.
10. Change the output folder on a ComfyUI whose `run_nvidia.bat` has `--cpu`, and run. **Expect:** only the flag changed, and `--cpu` is still there.
11. On a machine with no NVIDIA GPU: **Expect:** a red warning on System, **Next** on, no CPU question, and torch and the launcher untouched.
12. On **Download models only**, turn on **Select multiple**, pick two workloads at 16, tick one small model, and run. **Expect:** the file in its subfolder, each row labelled with its workload, and each version on Confirm.
13. The update log reads the script's output as UTF-8 (SDK 2.6.1). Run an update on the throwaway, as in step 4, and open the log file this run wrote into the ComfyUI folder: the name shown under "Full log saved as" on the Install stage (step 4 left an older one there; the box on the Install stage keeps only the last 300 lines). **Expect:** no rows of garbage such as `ΓûêΓûê`, no `>>====<<` frame and no "Formerly known as AIKnowledge2Go" line; after their `[time] [Info]` prefix, the first lines from the script are `::::::::::::  Updating ComfyUI ...  ::::::::::::::` and then `::::::: Checking Locations... ::::::::`. Then open `Update-ComfyUI.bat` in Notepad; don't run it, because run by hand without a `venv` folder it falls back to the system Python. **Expect:** the logo's `echo` lines (with `^|^|` and colour codes) still follow `chcp 65001` (the script is unchanged).

## 13. Install history (#51, SDK #108)

The records are in `%LocalAppData%\ITL-Shared\install-history\`: `<id>.json` and `<id>.log.txt` for each run, shared by every app that writes them. Use scratch install folders.

1. Start an install that fails before its folder exists: choose a folder on a drive that isn't there, or pull the network before Python downloads. **Expect:** **History** in the top bar lists it as failed, with its message; **View** shows the log and the report; **Open log** opens the file.
2. As a standard user choose `C:\ComfyUI` and let the install fail early. **Expect:** no log file beside the install, and the run is in History with its log.
3. Run a small install into a scratch folder to the end. **Expect:** the log file in the install folder as before; "This run is in History." on the result panel leads to the run; on the History screen **Open folder** opens the scratch folder.
4. End the installer in Task Manager during a run, start it again and open History. **Expect:** the run says "Did not finish", and its log ends where the run stopped.
5. Close the installer with the window's X during a run and confirm. **Expect:** after a restart the run says "Cancelled", not "Did not finish".
6. Copy a record's two files to a new id (same shape, for example another last digit, in both names) and change `app.name` in the copied `.json` to `DiffusionNexus Studio`. **Expect:** the app pills appear, the copy's tag is coloured, and every pill's number is the number of rows its click shows.
7. Delete the scratch folder of step 3 and reopen History. **Expect:** **Open folder** is greyed out, with "This folder does not exist."
8. Replace a record's `.log.txt` with a 20 MB text file. Press **Copy log**, then **View**. **Expect:** the clipboard holds the whole text; the page shows the last 1,000 lines with the note above them, and stays responsive.
9. Open History from the top bar while an install is running, then press **Back**. **Expect:** the running install is in the list as "Running"; Back leads to the install screen, still running.
10. Close the app and change `targetFolder` in a record's `.json` to a folder on a computer that is off (`\\\\192.0.2.1\\ai` in the file). Start the app and open History. **Expect:** all rows at once, and the pills and **Back** work; after about 20 seconds **Open folder** of that row greys out, with "This folder does not exist."

## 14. Fooocus starts, the ACE-Step shortcut, Forge's pinned packages (SDK 2.8.1; SDK #113, #114, #115)

Three faults of the install test of 2026-12-22. Use scratch install folders, and start every app the way a user does: with **Start app & close** on the result screen or with its shortcut, never with a command of your own. An app that starts for the first time installs or downloads more before its page appears.

1. Install Fooocus and start it. **Expect:** its console never shows `ImportError: cannot import name 'body_limit' from 'starlette.middleware'`; after its first-run download the Fooocus page opens in the browser. Before the fix every new Fooocus install stopped at that error.
2. Install ACE-Step with the shortcut options on. **Expect:** near its end the install log says "You can run ACE-Step using:" with a path that ends in `Start-ACE-Step.bat`; the Desktop and Start menu shortcuts point at that file, not at `Start-ACE-Step-API.bat`; a double click opens the interface. Shortcuts of an ACE-Step that was installed before are not repaired: make them again or install again.
3. Install Stable Diffusion WebUI Forge. **Expect:** inside the initial setup, above the line "Initial setup completed successfully via launch.py", the install log says "Re-applying requirements_versions.txt after the extensions' installers..." and then "Pinned requirements are in place."; Forge starts and its page opens.
4. Install Automatic1111. **Expect:** the same two log lines (there the pass finds every pin met), and it starts as before.

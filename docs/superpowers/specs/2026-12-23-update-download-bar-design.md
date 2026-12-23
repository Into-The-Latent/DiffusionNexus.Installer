# A real bar for the downloads on the Updates page (#93)

Short design for a small change to the Updates page (`Components/Pages/Home.razor`, route
`/updates`), the updater's state (`Services/UpdaterLog.cs`) and `wwwroot/app.css`. Everything
about that page this document does not mention stays as it is.

## 1. Why

While an app update downloads, the page shows the progress only as text. The App row reads
"App v3.0.16 is available. Downloading… 44%", and the Updater log gets a new line for every
whole percent that electron-updater reports, so one download writes about twenty lines
("Downloading... 0%", "Downloading... 2%", …) and pushes the lines that say something out of
sight. The owner saw this on the 3.0.16 Preview and asked for a real bar. The catalog download on
the same page is a text line with a percent too. The install screen already shows its downloads
with a `<progress>` bar in the accent colour.

## 2. Goals, non-goals, anti-goals

**Goals**

- A running app download is a bar that fills, under the App row.
- A running catalog download or apply has the same bar, under its text line.
- The Updater log says what happened, in a few lines.

**Non-goals**

- The wording of the two rows and of every other log line.
- The top bar's update button and the welcome screen's notices.
- A version bump, a tag or a release.

**Anti-goals**

- A bar that is on screen while nothing downloads (after "ready", after a failure, after a
  channel switch dropped the download).
- A bar that stands still and empty before the first percent arrives: that reads as "stuck".
- A bar and a text that disagree about the percent.

## 3. Approaches

1. **Bar in the row, log keeps start and end (chosen by the owner, 2026-12-23).** The percent is
   on screen once as a bar and once in the row's status text beside it. The log gets
   "Update available: X. Downloading..." and "Update X downloaded and ready to install.".
2. **Bar in the row, one log line that counts up in place.** The log would still show how far a
   failed download got, but the percent would move in three places at once. Not chosen.
3. **Only fold the log lines, no bar.** Solves the log, not what was asked for. Not considered
   further.

## 4. The design

**The app bar.** While `UpdaterLog.Status` is `Downloading`, the App row holds a fourth child, a
`<progress>` element, as a second line of that row: it starts under the version column and ends
at the row's right edge, above the row's bottom border. With `DownloadPercent` set, its value is
that whole percent of 100. With `DownloadPercent` still null (the update was found, no progress
yet) it has no `value` attribute, which browsers draw as a moving, indeterminate bar. In every
other state the element is not in the page. The row's status text is unchanged and keeps its
percent.

**The catalog bar.** While the catalog coordinator's phase is `Applying`, the existing text line
(`.catalog-progress`) is followed by a `<progress>` element. Its value is the percent of
`BytesReceived` in `TotalBytes` when the total is known and above zero, never above 100.
Otherwise (no progress yet, or a download without a known size) it has no `value` and is drawn
indeterminate. The text line is unchanged.

**The log.** `UpdaterLog.MarkProgress` no longer writes a line. It still updates
`DownloadPercent` and the status, still prints `[updater] Downloading... N%` to the console once
per whole percent (updater problems are diagnosed from the console when the window is not
available), and still raises `Changed` so the page re-renders.

One side effect is intended: a progress tick is no longer a log line, so it no longer ends the
"No update available … Last checked at" entry that a repeated check rewrites in place (#68).

**Look.** Both bars use the stylesheet's existing global `progress` rule (full width, .5rem high,
accent colour), as the install screen does. No new colour, no new element type.

## 5. Left to the builder

- The exact spacing of the two bars, judged on pictures of the real stylesheet.
- The names of the tests.

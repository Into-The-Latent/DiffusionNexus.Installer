# Strip arrows that can be seen and that say what is hidden (#90)

Short design for a small change to the welcome screen's software strip (the "jukebox":
`Welcome.razor`, `wwwroot/js/jukebox.js`, the `.jukebox*` rules in `wwwroot/app.css`).
It revises §12.1 of `2026-09-13-welcome-screen-design.md`; everything that section says and
this document does not mention stays as it is.

## 1. Why

Two things make it easy to miss an app on the welcome screen.

- **The arrows are hard to see.** They are 34 px circles in the panel grey (`--panel`) on the
  page's dark background, and the arrow that can do nothing is drawn at 30 % opacity on top.
- **Nothing says that apps are hidden.** The tile width was calculated so that six tiles fill a
  wide window exactly. Since the "Update or Download" tile was added the strip holds seven, so
  on a maximised window Forge is fully off screen and no cut-off tile hints at it. The small
  right arrow is the only sign.

## 2. Goals, non-goals, anti-goals

**Goals**

- An arrow with something behind it is the most visible control beside the strip.
- That arrow says how many apps are hidden on its side.
- An arrow with nothing behind it is clearly quiet, and still holds its place.

**Non-goals** (decided by the owner, 2026-12-22)

- Smaller tiles so that all seven fit on a wide window. The tiles stay big; Forge stays behind
  the arrow.
- A cut-off tile as the hint, page dots, or any second control for moving the strip.
- How far one click moves the strip, and every other screen.

**Anti-goals**

- A number that disagrees with the screen: a lit arrow without a number, a dim arrow with one,
  or a number that is not the number of tiles the user cannot see in full.
- An arrow or a fade drawn over a tile's picture.
- The strip moving sideways when an arrow changes shape.

## 3. Approaches

All three were built as mockups from the app's stylesheet and pictures and shown to the owner.

| | What it is | Trade-off |
|---|---|---|
| **A. Count on the arrow** (picked) | The lit arrow is a pill with `+N` under the chevron | The only one that says how many. No change to the tiles, no extra row. Needs the script to count. |
| B. Next tile sticks out | Tiles sized so half a tile always shows at the edge | Five whole tiles instead of six on a wide window, bigger tiles, one picture always cut. |
| C. Page dots under the strip | A row of dots, the wide one is the current page | Costs a row of height, small, says "2 pages" and not how many apps. |

Tile size was a second choice: **keep the big tiles** (picked) or shrink them to 217 px so all
seven fit from about 1600 px of window width. The owner keeps the big tiles.

## 4. Design

### 4.1 How the arrows look

Values are from the approved mockup. Colours are the app's own variables.

| | Lit (apps hidden on this side) | Dim (nothing on this side) |
|---|---|---|
| Shape | pill, 52 × 92 px, radius 26 px | circle, 52 × 52 px |
| Content | chevron, and `+N` under it | chevron only |
| Border | 2 px `--accent` | 2 px `--border` |
| Fill | `rgba(31, 184, 166, 0.18)` | none |
| Chevron | `--accent-hover` | `--muted` |
| Number | 16 px, weight 700, `--text`, tabular figures | none |
| Halo | `0 0 0 5px rgba(31, 184, 166, 0.10), 0 6px 18px rgba(0, 0, 0, 0.45)` | none |
| Opacity | 1 | 0.35 |

- **Hover on a lit arrow:** fill `--accent`, chevron and number `#06231f` (the colour the app
  already puts on a filled accent button).
- **Keyboard focus:** a 2 px `--accent-hover` outline, 3 px away from the button.
- **Chevron:** an inline SVG on a 24-unit box, 24 px, stroke `currentColor`, width 3.2, round
  caps and joins (`M15 5l-7 7 7 7` left, `M9 5l7 7-7 7` right), `aria-hidden`. Inline SVG is what
  `CommunityLinkIcon.razor` already does. It replaces the `❮ ❯` characters, whose weight
  depends on the font the machine picks.
- **Position:** the arrows are centred on the tile's *picture*, not on picture plus text. The
  picture is square and as wide as `--tile`, so no script is needed: the grid aligns to the top
  and each arrow takes `margin-top: calc(var(--tile) / 2 + 3px - <its height> / 2)` (3 px = the
  track's 2 px padding and the tile's 1 px border).
- **Columns:** the arrows stay in their own grid columns beside the track, 52 px wide in both
  states, with a 14 px gap (was 10 px). Lit and dim differ only in height, so the strip does
  not move.

### 4.2 What the number counts

`+N` on an arrow is **the number of tiles that are not fully on screen on that side**. A tile
the edge cuts off counts, however much of it still shows. (My call: "cannot see in full" is the
one rule that needs no threshold. One pixel of tolerance, as the edge check has today, because
layout widths are fractional.)

Only the browser knows what fits, so `jukebox.js` counts: for every child of the track it
compares the tile's rectangle with the track's rectangle. It reports the pair
`{ hiddenBefore, hiddenAfter }` to `Welcome.OnEdgesChanged`, at the start and whenever one of the
two numbers changes: after a scroll, a resized window, or a changed tile count. The three
observers that exist today stay as they are.

### 4.3 One fact instead of two

Today the script reports `atStart` / `atEnd` and the page turns that into enabled / disabled.
Adding the counts beside those two flags would give the page two facts that have to agree.
So the counts replace the flags:

- `JukeboxEdges(bool AtStart, bool AtEnd)` becomes `JukeboxEdges(int HiddenBefore, int HiddenAfter)`.
- An arrow is lit, enabled and shows `+N` exactly when its count is above zero. Otherwise it is
  dim, disabled and shows no number.

**Before the first report both arrows are dim.** (My call. Today the right arrow is lit from
the first render, but a click does nothing until the script has loaded, and the page cannot
know a number yet.) This is also the state the page stays in when the script cannot be loaded,
which is the fallback the page already has.

### 4.4 Tile width

The larger arrows take 132 px of the column instead of 88 px, so the widest tile goes from
264 px to **256 px**: `--tile: clamp(190px, 14vw, 256px)`.

The arithmetic, with the tile's border counted this time: the column caps at 1800 px, minus
48 px padding and 132 px for arrows and gaps leaves 1620 px of track; six tiles of 256 px with
their 2 px of border and five 14 px gaps are 1618 px. (The old comment's sum left the border
out: six tiles at 264 px are 1666 px in a 1664 px track.)

### 4.5 For screen readers

The count is part of the button's name; the visible `+N` is `aria-hidden`.

- Dim: `Previous software` / `More software` (as today).
- Lit: `Previous software, 2 hidden` / `More software, 2 hidden`.

### 4.6 Tests

- **Page (bUnit, `WelcomePageTests`):** both arrows dim before any report; a report lights the
  right side only and shows its number; no number inside a dim arrow; the button's name carries
  the count; both dim when both counts are zero; a click on a lit arrow still pages in its
  direction. The script-failure test keeps its meaning.
- **Script (`JukeboxScriptTests`):** the change guard compares the two counts; the property
  names the script sends are the record's property names (a mismatch would bind to zero and
  leave both arrows dim for ever, and no page test would see it).
- **Stylesheet (`StylesheetTests`):** the new tile clamp; the arrows' column is the same width
  lit and dim.
- **On screen, without a window:** the Release build served from a scratch copy and opened in a
  headless browser at 1900 × 900 and 1280 × 720: the right arrow reads `+1` and `+2`; after one
  click on the wide window the left arrow reads `+1` and the right one is dim.

## 5. Left to the builder

- Whether the script-failure `catch` in `Welcome.razor` still needs to set anything, now that
  dim is the starting state.
- Small CSS details the table does not fix (transition on hover, the exact gap between chevron
  and number), as long as the result matches the mockup.

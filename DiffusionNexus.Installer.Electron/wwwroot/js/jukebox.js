// Horizontal paging for the welcome screen's software strip.
//
// The strip is an ordinary scroll container, so a wheel, a trackpad, a drag and the keyboard
// already move it; this module exists so the < and > buttons move it too, and so those buttons can
// say how many tiles lie beyond each edge -- none being the button that has nowhere to go.
//
// `observe` is the only source of that answer, deliberately. Reading the position once per button
// click cannot work: `scrollTo` with smooth behaviour returns long before the scroll lands, a
// wheel moves the strip without any click at all, and a resized window changes how much of it fits
// without moving it. All three leave a button claiming something the strip has stopped agreeing
// with. Watching the element reports every one of them from the same place.

/// Reports how many tiles lie beyond each edge of the strip to .NET, now and whenever it changes.
/// Returns a handle whose dispose() detaches the listeners.
export function observe(track, owner) {
    if (!track) return { dispose() { } };

    let last = null;

    const report = () => {
        const next = hidden(track);
        // Only on a real change. A smooth scroll fires `scroll` dozens of times and the counts
        // change only when a tile crosses an edge; without this every frame is a round trip across
        // the circuit.
        if (last && last.hiddenBefore === next.hiddenBefore && last.hiddenAfter === next.hiddenAfter) return;
        last = next;
        owner.invokeMethodAsync('OnEdgesChanged', next);
    };

    // Open at the first tile. The strip has no memory worth restoring -- it is rebuilt on every
    // visit to this screen -- and the packaged app was found opening it scrolled to the far end
    // with the first tile sliced in half.
    //
    // `instant`, NOT `auto`: per CSSOM-View, `auto` means "use the element's computed
    // scroll-behavior", and .jukebox-track sets `scroll-behavior: smooth`. So `auto` here animates
    // -- the strip visibly slides back from the last tile to the first on every entry to the
    // screen, and the ResizeObserver below fires its first callback mid-flight, reporting the
    // position being left rather than the one being reached. This is where the strip starts, not
    // somewhere it travels to.
    track.scrollTo({ left: 0, behavior: 'instant' });

    track.addEventListener('scroll', report, { passive: true });

    // Catches a resized window: it changes how much of the strip fits without scrolling it, so it
    // does not fire `scroll`. Observing fires once immediately, which is also the initial report.
    const resize = new ResizeObserver(report);
    resize.observe(track);

    // Catches a changed tile count (Welcome rebuilds the strip when a catalog apply lands, #36).
    // The track's own box is set by the grid, so tiles coming or going change its scrollWidth
    // without resizing it, and the ResizeObserver above stays silent.
    const tiles = new MutationObserver(report);
    tiles.observe(track, { childList: true });

    return {
        dispose() {
            track.removeEventListener('scroll', report);
            resize.disconnect();
            tiles.disconnect();
        }
    };
}

/// Scrolls the strip one page in `direction` (-1 back, 1 forward). The observer reports where it
/// lands, so this returns nothing.
export function step(track, direction) {
    if (!track) return;

    // A page is most of the visible width, keeping one partly-visible tile on screen as an anchor.
    // The floor matters on a narrow window, where 80% of the width can be less than a single tile.
    const page = Math.max(track.clientWidth * 0.8, 200);
    const furthest = Math.max(0, track.scrollWidth - track.clientWidth);

    track.scrollTo({
        left: Math.min(furthest, Math.max(0, track.scrollLeft + direction * page)),
        behavior: 'smooth'
    });
}

/// Counts the tiles that are not fully on screen on each side. A tile the edge cuts off counts,
/// however much of it still shows: "cannot be seen in full" needs no threshold to argue about.
function hidden(track) {
    const box = track.getBoundingClientRect();
    let hiddenBefore = 0;
    let hiddenAfter = 0;

    for (const tile of track.children) {
        const rect = tile.getBoundingClientRect();
        // A pixel of tolerance on both sides: fractional layout widths mean a tile that ends at the
        // edge rarely lands exactly on it, and an exact comparison would count a whole tile as cut
        // off and leave the forward button lit at the far end.
        if (rect.left < box.left - 1) hiddenBefore++;
        else if (rect.right > box.right + 1) hiddenAfter++;
    }

    return { hiddenBefore, hiddenAfter };
}

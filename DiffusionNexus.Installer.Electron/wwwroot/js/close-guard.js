// Holds the window open while an install, a download or an update runs, and lets the app ask first
// (#71).
//
// Electron cancels a window close when the page's `beforeunload` handler sets `returnValue`, and
// shows no box of its own for it: the app shows its dialog instead. `app.quit()` goes through the
// same handler, so the app disarms the guard before it quits.
//
// The window can always be closed. The guard holds a close back only while it can hand it to the
// app: with the connection to the app gone, it holds nothing. A call to the app that fails or goes
// unanswered takes the guard off, so the close it held is lost and the next one goes through.
//
// A reload is never held. `beforeunload` fires for it too, and a reload during a run rejoins the
// running session and loses nothing -- held, it would become a close.

/// How long the app gets to take a close it was handed before the guard comes off.
const AnswerWithin = 5000;

/// The component to ask, while armed; null while not.
let owner = null;

/// False while Blazor is reconnecting or has given up. A close then goes through, and so does the
/// page reload the reconnect dialog does when the server has dropped the circuit -- holding that
/// reload back would leave the user with neither the old page nor a new one.
let connected = true;

const reconnectModal = document.getElementById('components-reconnect-modal');
reconnectModal?.addEventListener('components-reconnect-state-changed', event => {
    connected = event.detail?.state === 'hide';
});

/// Set once this page starts to reload (F5, Ctrl+R, location.reload()). The page is replaced
/// right after, and its successor arms the guard again. Without the Navigation API this stays
/// false, and the page behaves as it did before the guard came.
let reloading = false;

window.navigation?.addEventListener('navigate', event => {
    if (event.navigationType === 'reload') reloading = true;
});

/// Blazor's "An unhandled error has occurred" bar: the circuit is dead, and its Reload link is
/// the way out.
function errorShown() {
    const bar = document.getElementById('blazor-error-ui');
    return !!bar && getComputedStyle(bar).display !== 'none';
}

function onBeforeUnload(event) {
    if (!owner || !connected || reloading || errorShown()) return;

    // Both: preventDefault is the standard, returnValue is what Electron documents.
    event.preventDefault();
    event.returnValue = false;

    const asked = owner;
    const unanswered = new Promise((_, reject) => setTimeout(() => reject(new Error('No answer from the app.')), AnswerWithin));

    Promise.race([asked.invokeMethodAsync('OnCloseRequested'), unanswered]).catch(() => {
        // Only if no newer arm came in meanwhile: that one belongs to a page that can answer.
        // The window is not closed from here: what was held may have been a reload, and a closed
        // window ends the run.
        if (owner !== asked) return;
        disarm();
    });
}

/// Holds every close back and hands it to `dotNetRef.OnCloseRequested`, until disarm().
export function arm(dotNetRef) {
    owner = dotNetRef;
    window.addEventListener('beforeunload', onBeforeUnload);
}

/// Lets every close through again.
export function disarm() {
    owner = null;
    window.removeEventListener('beforeunload', onBeforeUnload);
}

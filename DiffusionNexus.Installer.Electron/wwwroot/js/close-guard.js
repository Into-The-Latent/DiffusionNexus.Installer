// Holds the window open while an install, a download or an update runs, and lets the app ask first
// (#71).
//
// Electron cancels a window close when the page's `beforeunload` handler sets `returnValue`, and
// shows no box of its own for it: the app shows its dialog instead. `app.quit()` goes through the
// same handler, so the app disarms the guard before it quits.
//
// The window can always be closed. The guard holds a close back only while it can hand it to the
// app: with the connection to the app gone, or a call to it that fails or goes unanswered, the
// close goes through as if there were no guard.

/// How long the app gets to take a close it was handed before the window closes anyway.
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

function onBeforeUnload(event) {
    if (!owner || !connected) return;

    // Both: preventDefault is the standard, returnValue is what Electron documents.
    event.preventDefault();
    event.returnValue = false;

    const asked = owner;
    const unanswered = new Promise((_, reject) => setTimeout(() => reject(new Error('No answer from the app.')), AnswerWithin));

    Promise.race([asked.invokeMethodAsync('OnCloseRequested'), unanswered]).catch(() => {
        // Only if no newer arm came in meanwhile: that one belongs to a page that can answer.
        if (owner !== asked) return;
        disarm();
        window.close();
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

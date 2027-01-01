// Posts the sign-out forms with fetch and then tells the other tabs of the browser, which reload: the session cookie is
// gone for the whole browser, but the circuit of another tab keeps the person until it reconnects. They are told only
// once the answer arrived, as a tab that reloads before would still send the cookie. Loaded once per page; importing it
// again does nothing.
const channel = new BroadcastChannel('homeblaze-sign-out');
channel.addEventListener('message', () => leave(() => location.reload()));

document.addEventListener('submit', event => {
    const form = event.target;
    if (!(form instanceof HTMLFormElement) || !form.hasAttribute('data-sign-out')) {
        return;
    }

    event.preventDefault();
    signOut(form);
});

// Takes away the prompt for unsaved text, as canceling it would keep the circuit of the person who signed out. A listener
// added here cannot stop the one of Blazor that prompts: Chromium runs those of the window in the order in which they were
// added, also one that captures. So the event of this document, which is left, can no longer be canceled.
function leave(navigate) {
    BeforeUnloadEvent.prototype.preventDefault = () => {};
    Object.defineProperty(BeforeUnloadEvent.prototype, 'returnValue', { set() {} });
    navigate();
}

async function signOut(form) {
    if (form.dataset.submitting === 'true') {
        return;
    }

    form.dataset.submitting = 'true';
    let isSignedOut = false;
    try {
        const response = await fetch(form.action, {
            method: 'POST',
            body: new FormData(form),
            credentials: 'same-origin',
            redirect: 'manual'
        });

        // The endpoint answers a redirect to the root of the app, and a refusal, such as of the token, with an error.
        isSignedOut = response.type === 'opaqueredirect';
    } catch {
        // The browser posts the form below and shows what went wrong.
    }

    if (isSignedOut) {
        channel.postMessage('signed-out');
        leave(() => location.assign(document.baseURI));
    } else {
        delete form.dataset.submitting;
        form.submit();
    }
}

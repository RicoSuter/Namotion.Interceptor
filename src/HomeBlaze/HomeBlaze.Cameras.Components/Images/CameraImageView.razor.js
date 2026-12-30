// An answer is lost when the connection to the server breaks before it arrives, and its promise then stays open. This is
// longer than a camera takes for a picture, in milliseconds. The download after the answer has no limit: it fails by itself
// when the connection breaks.
const answerTimeout = 60000;

// The wait after a call that failed or got no answer, in milliseconds.
const retryDelay = 10000;

// Asks the server for the picture of a CameraImageView while the view is visible: scrolled into view, in the foreground tab.
// Returns a handle with refresh(), which asks now if the view is visible, and dispose().
export function watchImage(container, image, server) {
    let isInView = false;
    let isDisposed = false;
    let isRefreshing = false;
    let isRefreshRequested = false;
    let shownId = 0;
    let url = null;
    let timer;

    const show = (update, data) => {
        const previousUrl = url;
        url = data ? URL.createObjectURL(new Blob([data], { type: update.contentType })) : null;
        if (url) {
            image.src = url;
        } else {
            image.removeAttribute('src');
        }

        image.hidden = !url;
        shownId = update.id;
        if (previousUrl) {
            URL.revokeObjectURL(previousUrl);
        }
    };

    // The answer includes the start of the download, whose message can be lost as well.
    const ask = async () => {
        const update = await server.invokeMethodAsync('RefreshAsync', shownId);
        return { update, stream: update?.data ? await update.data.stream() : null };
    };

    const waitForAnswer = async answer => {
        let timeout;
        try {
            return await Promise.race([
                answer,
                new Promise((_, reject) => { timeout = setTimeout(() => reject(new Error('No answer')), answerTimeout); })
            ]);
        } finally {
            clearTimeout(timeout);
        }
    };

    // Returns the milliseconds until the next call, or null when the server says when to call.
    const loadAndShow = async () => {
        try {
            const { update, stream } = await waitForAnswer(ask());
            const data = stream ? await new Response(stream).arrayBuffer() : null;
            if (!isDisposed && update && update.id !== shownId) {
                show(update, data);
            }

            return update ? update.delay : null;
        } catch {
            return retryDelay;
        }
    };

    const refresh = async () => {
        clearTimeout(timer);
        if (isDisposed || !isInView || document.visibilityState !== 'visible') {
            return;
        }

        if (isRefreshing) {
            isRefreshRequested = true;
            return;
        }

        isRefreshing = true;
        isRefreshRequested = false;
        const delay = await loadAndShow();
        isRefreshing = false;
        if (isRefreshRequested) {
            refresh();
        } else if (delay !== null && !isDisposed) {
            clearTimeout(timer);
            timer = setTimeout(refresh, delay);
        }
    };

    const observer = new IntersectionObserver(entries => {
        isInView = entries[entries.length - 1].isIntersecting;
        refresh();
    });

    observer.observe(container);
    document.addEventListener('visibilitychange', refresh);

    return {
        refresh: () => { refresh(); },
        dispose: () => {
            isDisposed = true;
            clearTimeout(timer);
            observer.disconnect();
            document.removeEventListener('visibilitychange', refresh);
            if (url) {
                URL.revokeObjectURL(url);
            }
        }
    };
}

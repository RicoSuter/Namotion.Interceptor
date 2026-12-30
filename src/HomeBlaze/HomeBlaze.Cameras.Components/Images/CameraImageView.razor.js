// An answer is lost when the connection to the server breaks before it arrives, and its promise then stays open. This is
// longer than a camera takes for a picture and its way to the browser, in milliseconds.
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

    const show = update => {
        const previousUrl = url;
        url = update.data ? URL.createObjectURL(new Blob([update.data], { type: update.contentType })) : null;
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
            const update = await waitForAnswer(server.invokeMethodAsync('RefreshAsync', shownId));
            if (!isDisposed && update && update.id !== shownId) {
                show(update);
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

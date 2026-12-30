// The camera ends a move by itself after 2 seconds, in milliseconds.
const repeatDelay = 1000;

// An answer is lost when the connection to the server breaks before it arrives, and its promise then stays open. This is longer
// than the 10 seconds that a camera has to answer, in milliseconds.
const answerTimeout = 15000;

// Moves the camera of CameraMovementControls while one of its buttons is held with the mouse, a finger or the keyboard, and
// stops it once when that ends for any reason. Returns a handle with dispose(), after which the server stops the camera.
export function watchButtons(container, server) {
    const listeners = new AbortController();

    // The current press, a new object for each one, so that what an earlier one still waits for has no effect.
    let press = null;

    const on = (target, type, handler) => target.addEventListener(type, handler, { signal: listeners.signal, capture: true, passive: false });

    const end = () => {
        if (press) {
            delete press.button.dataset.held;
            press = null;
            server.invokeMethodAsync('StopAsync').catch(() => { /* Without a connection, the camera stops by itself. */ });
        }
    };

    // The next move waits for the answer to this one, so none queue up when the camera or the connection is slow.
    const move = async current => {
        const startedAt = performance.now();
        let isMoving = false;
        try {
            isMoving = current.button.isConnected && await waitForAnswer(server.invokeMethodAsync('MoveAsync', current.button.dataset.direction));
        } catch {
            // The connection is broken or the camera takes too long.
        }

        if (press !== current) {
            return;
        }

        if (!isMoving) {
            end();
            return;
        }

        setTimeout(() => {
            if (press === current) {
                move(current);
            }
        }, repeatDelay - (performance.now() - startedAt));
    };

    // Any other finger, mouse button or key that goes down ends a press and starts none.
    const start = (button, pointerId) => {
        if (press) {
            end();
        } else if (button) {
            press = { button, pointerId };
            button.dataset.held = '';
            move(press);
        }
    };

    const findButton = target => container.contains(target) ? target.closest('button') : null;

    on(window, 'pointerdown', event => {
        const button = event.isPrimary && event.button === 0 ? findButton(event.target) : null;
        start(button, event.pointerId);
        if (press) {
            button.setPointerCapture(event.pointerId);
        }
    });

    // A captured pointer reports no leaving. A mouse whose main button is released while another one is held reports only this.
    on(window, 'pointermove', event => {
        if (press && press.pointerId === event.pointerId) {
            const box = press.button.getBoundingClientRect();
            const isInside = event.clientX >= box.left && event.clientX <= box.right && event.clientY >= box.top && event.clientY <= box.bottom;
            if (!isInside || !(event.buttons & 1)) {
                end();
            }
        }
    });

    on(window, 'keydown', event => {
        const button = event.key === ' ' || event.key === 'Enter' ? findButton(event.target) : null;
        if (button) {
            event.preventDefault();
        }

        // With one of these keys, some systems do not report the release of the other key.
        const hasModifier = event.ctrlKey || event.metaKey || event.altKey;
        if (!event.repeat) {
            start(hasModifier ? null : button);
        }
    });

    for (const type of ['pointerup', 'pointercancel', 'lostpointercapture', 'keyup']) {
        on(window, type, end);
    }

    on(window, 'blur', event => {
        if (event.target === window || event.target === press?.button) {
            end();
        }
    });
    on(document, 'visibilitychange', end);
    on(container, 'contextmenu', event => event.preventDefault());

    // An iPhone opens its text magnifier when a hold follows a tap, also where no text can be selected. The pointer events go on.
    on(container, 'touchstart', event => {
        if (findButton(event.target)) {
            event.preventDefault();
        }
    });

    return {
        dispose: () => {
            listeners.abort();
            press = null;
        }
    };
}

async function waitForAnswer(answer) {
    let timer;
    try {
        return await Promise.race([
            answer,
            new Promise((_, reject) => { timer = setTimeout(() => reject(new Error('No answer')), answerTimeout); })
        ]);
    } finally {
        clearTimeout(timer);
    }
}

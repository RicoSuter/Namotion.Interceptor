// iPhones have only the first one, from iOS 17.1 on.
const MediaSourceType = window.ManagedMediaSource ?? window.MediaSource;

// All in milliseconds.
const checkInterval = 500;
const reconnectDelay = 2000;
const answerTimeout = 10000; // An answer of the server is lost when its connection breaks.
const openingTimeout = 30000; // Longer than the server tries to reach a camera.
const standstillNotice = 3000;
const standstillTimeout = 10000; // Longer than the time to the next key frame, for which a slow browser waits.

// All in seconds.
const maximumDelay = 3;
const catchUpDelay = 0.8;
const jumpDelay = 0.3;

const maximumPlayed = 30;

const decodingError = 'The browser could not decode the video.';

// 1000 is the usual end, for example because the camera got another configuration. 1003 says that no browser can play the
// video, because it is not H.264.
const closeStates = { 1000: 'connecting', 1003: 'unsupported' };

// Plays the live video of a CameraVideoView while it is visible: scrolled into view, in the foreground tab. It starts anew
// whenever it becomes visible, so it never continues where a phone was locked. Returns a handle with setPaused() and dispose().
export function playVideo(server, video, address, isPaused) {
    let isInView = false;
    let isGone = false;
    let isDisposed = false;
    let isActive = false;
    let connection = null;
    let checkTimer;
    let reconnectTimer;
    let undecodableCount = 0; // Connections in a row that failed to decode before their first picture.

    // A state is reported until the server has confirmed it, because a report is lost while the connection is broken.
    let state = { name: 'connecting', error: null };
    let reportedState = state;
    let isReporting = false;

    const report = async () => {
        if (isReporting || isDisposed || reportedState === state) {
            return;
        }

        isReporting = true;
        const current = state;
        try {
            address = await waitForAnswer(server.invokeMethodAsync('Report', current.name, current.error));
            reportedState = current;
        } catch {
            // The next check reports again.
        }

        isReporting = false;
        if (address === null) {
            isGone = true;
            update();
        } else if (reportedState === current) {
            report();
        }
    };

    // Each call is reported, also with the same state, because the answer says whether the camera still exists.
    const setState = (name, error = null) => {
        state = { name, error };
        report();
    };

    const connect = () => {
        if (!MediaSourceType) {
            setState('unsupported');
            return;
        }

        connection = openConnection(video, address, () => undecodableCount = 0, (name, error) => {
            connection = null;
            if (name === 'undecodable') {
                // Only the second one in a row says that it is not just a damaged picture.
                undecodableCount++;
                name = undecodableCount > 1 ? 'unsupported' : 'error';
            }

            setState(name, error);
            if (name !== 'unsupported') {
                reconnectTimer = setTimeout(connect, reconnectDelay);
            }
        });
    };

    const check = () => {
        const name = connection?.keepUp();
        if (name && name !== state.name) {
            setState(name);
        } else {
            report();
        }
    };

    const update = () => {
        const isWanted = isInView && !isPaused && !isGone && !isDisposed && document.visibilityState === 'visible';
        if (isWanted === isActive) {
            return;
        }

        isActive = isWanted;
        if (isActive) {
            checkTimer = setInterval(check, checkInterval);
            connect();
            return;
        }

        clearInterval(checkTimer);
        clearTimeout(reconnectTimer);
        connection?.close();
        connection = null;

        // An unsupported video is tried again as well, but the images stay until it plays.
        if (!isGone && state.name !== 'unsupported') {
            setState('connecting');
        }
    };

    const observer = new IntersectionObserver(entries => {
        isInView = entries[entries.length - 1].isIntersecting;
        update();
    });

    // The attribute has no effect on an element that a script created, and only a muted video starts without a click.
    video.muted = true;
    video.disableRemotePlayback = true; // ManagedMediaSource does not open without it.
    observer.observe(video);
    document.addEventListener('visibilitychange', update);

    return {
        setPaused: value => {
            isPaused = value;
            update();
        },
        dispose: () => {
            isDisposed = true;
            observer.disconnect();
            document.removeEventListener('visibilitychange', update);
            update();
        }
    };
}

// One WebSocket and what plays its video. Calls onPlaying whenever pictures start to move, and onEnd once with the state
// after it, unless it is closed before. That state is 'undecodable' when the browser failed to decode the first picture.
// keepUp() must be called regularly. It stays close to the newest picture and returns the state, or null before the first
// picture.
function openConnection(video, address, onPlaying, onEnd) {
    const listeners = new AbortController();
    const source = new MediaSourceType();
    const sourceUrl = URL.createObjectURL(source);
    const queue = [];
    const keyFrameTimes = []; // Of the key frames that are queued or buffered.
    let socket;
    let buffer;
    let reason;
    let hasPlayed = false;
    let position = 0;
    let movedAt = performance.now();

    const on = (target, type, handler) => target.addEventListener(type, handler, { signal: listeners.signal });

    const close = () => {
        listeners.abort();
        socket?.close();
        queue.length = 0;
        delete video.dataset.playing;
        video.removeAttribute('src');
        video.load();
        URL.revokeObjectURL(sourceUrl);
    };

    const end = (state, error) => {
        if (!listeners.signal.aborted) {
            close();
            onEnd(state, error);
        }
    };

    const play = () => video.play().catch(error => {
        // An iPhone that saves power plays no video without a tap. Any other failure is followed by an event or a standstill.
        if (error.name === 'NotAllowedError') {
            end('unsupported');
        }
    });

    const fail = () => {
        const code = video.error?.code;
        if (code === MediaError.MEDIA_ERR_DECODE || code === MediaError.MEDIA_ERR_SRC_NOT_SUPPORTED) {
            end(hasPlayed ? 'error' : 'undecodable', decodingError);
        } else {
            end('error');
        }
    };

    // A removal also takes the pictures up to the next key frame. So it ends just before the key frame of the picture that
    // is shown, because an end that is rounded to after it would take all pictures that are still to come.
    const removePlayed = () => {
        const current = keyFrameTimes.findLastIndex(time => time <= video.currentTime);
        if (current > 0 && keyFrameTimes[current] - keyFrameTimes[0] > maximumPlayed) {
            buffer.remove(0, keyFrameTimes[current] - 0.01);
            keyFrameTimes.splice(0, current);
        }
    };

    const append = () => {
        if (!buffer || buffer.updating) {
            return;
        }

        try {
            if (queue.length > 0) {
                buffer.appendBuffer(queue.shift());
            } else {
                removePlayed();
            }
        } catch {
            // The buffer is full, or the browser gave up the video.
            fail();
        }
    };

    const receive = message => {
        if (typeof message.data !== 'string') {
            const keyFrameTime = getKeyFrameTime(message.data);
            if (keyFrameTime !== null) {
                keyFrameTimes.push(keyFrameTime);
            }

            queue.push(message.data);
            append();
        } else if (!message.data.startsWith('video/')) {
            reason = message.data; // The server closes the connection now, and its status tells the state.
        } else if (MediaSourceType.isTypeSupported(message.data)) {
            buffer = source.addSourceBuffer(message.data);
            on(buffer, 'updateend', append);
        } else {
            end('unsupported');
        }
    };

    const connect = () => {
        const url = new URL(address, document.baseURI);
        url.protocol = url.protocol === 'https:' ? 'wss:' : 'ws:';
        socket = new WebSocket(url);
        socket.binaryType = 'arraybuffer';
        on(socket, 'message', receive);

        on(socket, 'close', event => end(closeStates[event.code] ?? 'error', reason));
    };

    // Moves the video when it is too far behind, and otherwise lets it catch up.
    const followNewestPicture = () => {
        const last = video.buffered.length - 1;
        if (last < 0) {
            return;
        }

        const start = video.buffered.start(last);
        const newest = video.buffered.end(last);
        const delay = newest - video.currentTime;
        if (video.currentTime < start || delay > maximumDelay) {
            video.currentTime = Math.max(start, newest - jumpDelay);
            position = video.currentTime;
        } else {
            video.playbackRate = delay > catchUpDelay ? 1.5 : 1;
        }
    };

    on(source, 'sourceopen', connect);
    on(video, 'error', fail);
    on(video, 'playing', () => {
        hasPlayed = true;
        movedAt = performance.now();
        video.dataset.playing = '';
        onPlaying();
    });

    video.src = sourceUrl;
    play();

    return {
        close,
        keepUp: () => {
            const now = performance.now();
            if (video.currentTime !== position) {
                position = video.currentTime;
                movedAt = now;
            }

            const standstill = now - movedAt;
            if (standstill > (hasPlayed ? standstillTimeout : openingTimeout)) {
                end('error');
                return null;
            }

            followNewestPicture();
            if (video.paused) {
                play();
            }

            if (!hasPlayed) {
                return null;
            }

            return standstill > standstillNotice ? 'connecting' : 'live';
        }
    };
}

// The time of a fragment in seconds when it is a key frame, and otherwise null. FragmentedMp4 writes one picture into each
// fragment and all fields at fixed places.
function getKeyFrameTime(data) {
    const view = new DataView(data);
    const isFragment = view.getUint32(4) === 0x6d6f6f66; // moof
    return isFragment && view.getUint32(96) === 0x02000000 ? Number(view.getBigUint64(60)) / 90000 : null;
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

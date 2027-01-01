// Requests the keep-alive path, AccountEndpoints.KeepAlivePath, while the page is open, as only a request, not the
// circuit, renews the session cookie; see the account endpoints in architecture/design/security.md.
let timer;

// Starts the requests once per page; starting them again does nothing.
export function start(path) {
    timer ??= setInterval(() => {
        fetch(path, { credentials: 'same-origin' }).catch(() => {
            // Offline; the next request tries again.
        });
    }, 60 * 60 * 1000);
}

// Requests the keep-alive endpoint (AccountEndpoints.KeepAlivePath) once an hour while the page is open, as only a request
// renews the session cookie and the circuit of the page sends none. Every answer is ignored: a refusal can pass, such as
// while the server restarts, and is harmless. Loaded once per page; importing it again does nothing.
setInterval(() => {
    fetch('account/keep-alive', { credentials: 'same-origin', cache: 'no-store' }).catch(() => {
        // Offline; the next request tries again.
    });
}, 60 * 60 * 1000);

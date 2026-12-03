// Requests the keep-alive endpoint (AccountEndpoints.KeepAlivePath) once an hour while the page is open, as only a request,
// not the circuit, renews the session cookie: the cookie handler renews it, because the stamp check, due every 5 minutes,
// requests a refresh. The answer is ignored. Loaded once per page; importing it again does nothing.
setInterval(() => {
    fetch('account/keep-alive', { credentials: 'same-origin' }).catch(() => {
        // Offline; the next request tries again.
    });
}, 60 * 60 * 1000);

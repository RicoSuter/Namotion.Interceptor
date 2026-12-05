// Requests AccountEndpoints.KeepAlivePath while the page is open, as only a request, not the circuit, renews the session
// cookie; see the account endpoints in architecture/design/security.md. Loaded once per page; importing it again does nothing.
setInterval(() => {
    fetch('account/keep-alive', { credentials: 'same-origin' }).catch(() => {
        // Offline; the next request tries again.
    });
}, 60 * 60 * 1000);

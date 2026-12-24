// Goes to a field, also to one in settings that are collapsed.
export function focusField(id) {
    const field = document.getElementById(id);
    // The line that opens collapsed settings is visible without them.
    const hidden = field?.matches('summary') ? field.closest('details').parentElement : field;
    for (let details = hidden?.closest('details'); details; details = details.parentElement?.closest('details')) {
        details.open = true;
    }

    if (field && !isVisible(field)) {
        field.scrollIntoView({ block: 'center' });
    }

    field?.focus({ preventScroll: true });
}

// Whether a field is already where the owner sees it, so that nothing has to move.
function isVisible(field) {
    const box = field.getBoundingClientRect();
    const settings = field.closest('.energy-editor-content')?.getBoundingClientRect();
    return settings !== undefined && box.top >= Math.max(settings.top, 0) && box.bottom <= Math.min(settings.bottom, window.innerHeight);
}

// A browser gives an empty text both for a date without any part and for one with only some of them.
export function isIncomplete(id) {
    return document.getElementById(id)?.validity.badInput ?? false;
}

// The dialog that creates an energy manager closes on Escape and loses everything that was entered, also while only a list is open. So this key stops
// here and closes the list. In the other dialog it closes the list as well. The whole dialog listens, because Safari gives a pressed button no focus and
// sends the key to what is around the editor.
export function closeListsOnEscape(editor, component) {
    const dialog = editor.closest('.mud-dialog') ?? editor;
    const close = event => {
        // The dialog stays when the owner goes back and chooses another type.
        if (!editor.isConnected) {
            dialog.removeEventListener('keydown', close, { capture: true });
            return;
        }

        if (event.key !== 'Escape') {
            return;
        }

        const overlay = findOpenOverlay(editor);
        if (document.querySelector('.mud-popover-open')) {
            event.stopPropagation();
            component.invokeMethodAsync('CloseOpenListAsync');
        } else if (overlay) {
            event.stopPropagation();
            editor.querySelector(`[aria-controls="${overlay.id}"]`).focus();
            component.invokeMethodAsync('CloseOverlays');
        }
    };
    dialog.addEventListener('keydown', close, { capture: true });
}

// Keeps the field that is edited where it is in the window while the settings around it get higher or lower. An edit can change the text at a field above it,
// for example in another part of the year, and at the end of a section a shorter text below it leaves less to scroll. Safari does not do it by itself, and the
// other browsers only for what is above, so it is switched off there. It listens to the editor, because loading changed settings replaces what is in it.
export function keepFieldInPlace(editor) {
    let field = null;
    // Within the settings and not in the window, so that scrolling does not count as a move of the field.
    let place = 0;
    let scrolled = 0;
    const getSettings = () => field.closest('.energy-editor-content');
    const getPlace = settings => field.getBoundingClientRect().top - settings.getBoundingClientRect().top + settings.scrollTop;
    const remember = () => {
        const settings = getSettings();
        [place, scrolled] = [getPlace(settings), settings.scrollTop];
    };
    // A pressed button may move with what it opens or removes, so only fields count. Safari does not say that such a button was entered.
    const enter = event => {
        field = event.target.matches('input') ? event.target : event.target.closest('.mud-input-control')?.querySelector('input') ?? null;
        if (field && getSettings()) {
            remember();
        } else {
            field = null;
        }
    };
    const keep = () => {
        // Another section is shown, or the field was removed.
        if (!field?.getClientRects().length) {
            field = null;
            return;
        }

        // On a low screen the whole dialog scrolls, so more room here would only make it longer.
        const settings = getSettings();
        if (getComputedStyle(settings).overflowY !== 'auto') {
            remember();
            return;
        }

        const end = settings.scrollHeight - settings.clientHeight;
        // The browser has scrolled back because the settings got shorter.
        const lost = settings.scrollTop < scrolled && settings.scrollTop >= end - 1 ? scrolled - settings.scrollTop : 0;
        const move = getPlace(settings) - place + lost;
        // Setting the same position again would stop a scrolling that is still going on.
        if (Math.abs(move) >= 0.5) {
            const target = settings.scrollTop + move;
            if (target - end > 0.5) {
                settings.style.paddingBottom = `${parseFloat(getComputedStyle(settings).paddingBottom) + target - end}px`;
            }

            settings.scrollTop = target;
        }

        remember();
    };
    editor.addEventListener('pointerdown', enter);
    editor.addEventListener('focusin', enter);
    // Captured, because this event does not bubble.
    editor.addEventListener('scroll', () => scrolled = field ? getSettings()?.scrollTop ?? 0 : 0, { capture: true });
    new MutationObserver(keep).observe(editor, { attributes: true, characterData: true, childList: true, subtree: true });
    // Turning a phone moves everything, which the next edit must not undo.
    new ResizeObserver(() => {
        if (field && getSettings()) {
            remember();
        }
    }).observe(editor);
}

// The lists of the sections and of the problems cover the settings, so they close with a tap or the focus on something else.
export function closeOverlaysWhenLeft(editor, component) {
    const close = event => {
        const overlay = findOpenOverlay(editor);
        if (overlay && !event.target.closest('.energy-overlay-host')?.contains(overlay)) {
            component.invokeMethodAsync('CloseOverlays');
        }
    };
    const dialog = editor.closest('.mud-dialog') ?? editor;
    dialog.addEventListener('focusin', close);
    dialog.addEventListener('pointerdown', close);
}

// With enough room, the list of the sections covers nothing and is always there.
function findOpenOverlay(editor) {
    return [...editor.querySelectorAll('.energy-overlay-open')].find(overlay => getComputedStyle(overlay).position === 'absolute');
}

// Selects the text of a list that is entered, so that typing searches for something else. Here and not by the list itself, whose script arrives late on
// a slow connection and takes the focus back from the field that the owner has gone to since.
export function selectTextOfLists(editor) {
    let entered = null;
    editor.addEventListener('focusin', event => {
        entered = event.target.matches('.mud-select-input, .mud-autocomplete input') ? event.target : null;
        entered?.select();
    });
    editor.addEventListener('click', event => {
        // The click that enters a field also places the cursor, which removes the selection.
        if (event.target === entered) {
            entered.select();
        }

        entered = null;
    });
}

// A section starts at its top, also after another one was scrolled.
export function scrollToTop(editor) {
    const settings = editor.querySelector('.energy-editor-content');
    settings?.style.removeProperty('padding-bottom');
    // On a low screen not the settings but the whole dialog scrolls.
    settings?.scrollTo({ top: 0 });
    editor.closest('.mud-dialog-content')?.scrollTo({ top: 0 });
}

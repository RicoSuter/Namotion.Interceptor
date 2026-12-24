// A tab starts at its top, also after another one was scrolled.
export function showStart(tabs) {
    tabs.querySelector('.mud-tabs-panels')?.scrollTo({ top: 0 });

    // On a small screen the page scrolls, and the tabs may have left it. Their scroll margin is the height of the bar above them.
    if (tabs.getBoundingClientRect().top < parseFloat(getComputedStyle(tabs).scrollMarginTop)) {
        tabs.scrollIntoView({ block: 'start' });
    }
}

const leftProperty = '--history-chart-plot-left';
const rightProperty = '--history-chart-plot-right';
const readyAttribute = 'data-plot-ready';

// The least space between two labels of the time axis of bars, in pixels.
const barLabelGap = 8;

// The least space before the newest label when it is moved back inside the box, in pixels. It is smaller, so a move of a
// few pixels does not hide labels that still stand apart.
const movedBarLabelGap = 4;

// How long a plot is left drawn at another size than its box before it is given the size of its box, in milliseconds. It
// is longer than MudChart takes to follow a resize, which reports the size at most every 200 ms and builds at most every
// 200 ms, so a plot that is still following its box is left to MudChart.
const outdatedSizeDelay = 1000;

// The follower that owns the ready attribute and the margins of each view, so a superseded follower that is disposed after
// a newer one started leaves them alone.
const followers = new WeakMap();

// Follows the plot that MudChart draws in the lines. It marks the chart view as ready once MudChart has placed its
// value labels: it draws them left of the chart first, measures them and draws again with room for them, and the view
// hides the chart and its bands until then, so they appear where they stay. With alignBands it also keeps the
// distances of the plot area from the edges of the chart view in two CSS properties of the view, which the bands use
// as their margins. MudChart draws again whenever its size or its labels change, so every redraw is followed. Returns
// a handle that stops it. A view has one follower at a time: the latest replaces an earlier one.
//
// MudChart sizes its drawing by a throttled observer of MudBlazor that can report an earlier size after the latest one
// and with a newer timestamp, when its delayed report runs after a resize it reported at once. The drawing then keeps that
// size, nothing changes any more and the view would never be ready. So a plot that stays drawn at another size than its
// box is given the size of its box through the plot, a reference to an object with OnDrawnSizeOutdated.
export function followPlot(lines, alignBands, plot) {
    const view = lines?.parentElement;

    // The element is gone when the chart was removed while this module loaded.
    if (!view) {
        return { dispose: () => { } };
    }

    let outdatedSizeCheck = null;
    const checkOutdatedSize = () => {
        outdatedSizeCheck = null;
        const size = getOutdatedSize(lines);
        if (size) {
            // The timestamp is newer than every report of the observer of MudChart before, which uses the same clock.
            plot.invokeMethodAsync('OnDrawnSizeOutdated', size.width, size.height, Date.now()).catch(() => { });
        }
    };

    const update = () => {
        // A view that is not displayed, like one in a hidden tab, has no plot to measure. It keeps its margins, and the
        // resize observer updates them when it is shown again.
        const box = view.getBoundingClientRect();
        if (box.width === 0) {
            return;
        }

        thinBarLabels(lines);
        if (!view.hasAttribute(readyAttribute) && isPlaced(lines)) {
            view.setAttribute(readyAttribute, '');
        }

        // Every change starts the wait again, and a plot drawn at the size of its box ends it.
        if (outdatedSizeCheck !== null) {
            clearTimeout(outdatedSizeCheck);
            outdatedSizeCheck = null;
        }

        if (plot && getOutdatedSize(lines)) {
            outdatedSizeCheck = setTimeout(checkOutdatedSize, outdatedSizeDelay);
        }

        if (!alignBands) {
            return;
        }

        // A horizontal grid line spans the plot area from its left to its right edge. A compact chart draws no grid
        // lines and its plot fills the view, so its bands need no margins.
        const gridLine = [...lines.querySelectorAll('.mud-charts-grid path')]
            .map(path => path.getBoundingClientRect())
            .find(line => line.height < 1 && line.width > 0);
        if (!gridLine) {
            view.style.removeProperty(leftProperty);
            view.style.removeProperty(rightProperty);
            return;
        }

        // A view in a scaled canvas is drawn larger or smaller than its layout, and the margins are layout pixels.
        const scale = view.offsetWidth / box.width;
        setProperty(view, leftProperty, (gridLine.left - box.left) * scale);
        setProperty(view, rightProperty, (box.right - gridLine.right) * scale);
    };

    // Blazor replaces the style attribute of the view when its style changes, which drops the properties.
    const changes = new MutationObserver(update);
    changes.observe(lines, { subtree: true, childList: true, attributes: true, attributeFilter: ['d', 'viewBox'] });
    changes.observe(view, { attributes: true, attributeFilter: ['style'] });
    const resizes = new ResizeObserver(update);
    resizes.observe(lines);

    const handle = {
        dispose: () => {
            changes.disconnect();
            resizes.disconnect();
            if (outdatedSizeCheck !== null) {
                clearTimeout(outdatedSizeCheck);
                outdatedSizeCheck = null;
            }

            if (followers.get(view) === handle) {
                followers.delete(view);
                view.removeAttribute(readyAttribute);
                view.style.removeProperty(leftProperty);
                view.style.removeProperty(rightProperty);
            }
        }
    };

    followers.set(view, handle);
    update();
    return handle;
}

// Whether the chart is drawn at the size of its box with every value label inside it. The first svg is the chart. A
// stacked chart of buckets without a value draws no segment, so its group of series counts as drawn.
function isPlaced(lines) {
    const chart = lines.querySelector('svg');
    if (!chart?.viewBox.baseVal || !chart.querySelector('.mud-charts-timeseries-series path, .mud-charts-bar-series path, .mud-charts-stackedbar-series')) {
        return false;
    }

    const box = getBoxSize(chart);
    const size = chart.getBoundingClientRect();
    return box.width > 0 &&
        isDrawnAt(chart, box) &&
        [...chart.querySelectorAll('.mud-charts-yaxis text')]
            .every(text => text.textContent.trim() === '' || text.getBoundingClientRect().left >= size.left - 1);
}

// The size of the box of the chart, in whole pixels as the observer of MudChart reports it, when the chart is drawn at
// another size, or null.
function getOutdatedSize(lines) {
    const chart = lines.querySelector('svg');
    if (!chart?.viewBox.baseVal) {
        return null;
    }

    const box = getBoxSize(chart);
    return box.width > 0 && box.height > 0 && !isDrawnAt(chart, box)
        ? { width: Math.floor(box.width), height: Math.floor(box.height) }
        : null;
}

// The computed size is in layout pixels in every browser, unlike the client size of an svg, and a scaled canvas does not
// change it, unlike the drawn size.
function getBoxSize(chart) {
    const style = getComputedStyle(chart);
    return { width: parseFloat(style.width), height: parseFloat(style.height) };
}

// The viewBox is in layout pixels, which MudChart rounds down.
function isDrawnAt(chart, box) {
    const viewBox = chart.viewBox.baseVal;
    return Math.abs(viewBox.width - box.width) <= 1 && Math.abs(viewBox.height - box.height) <= 1;
}

// MudChart labels every group of bars, also where the labels overlap, so only every so many are shown, counted from the
// newest one. A label that is hidden keeps its text, which the tooltip of its bars shows.
function thinBarLabels(lines) {
    const chart = lines.querySelector('svg');
    if (!chart?.querySelector('.mud-charts-bar-series, .mud-charts-stackedbar-series')) {
        return;
    }

    const labels = [...chart.querySelectorAll('.mud-charts-xaxis text')];
    if (labels.length < 2) {
        return;
    }

    const spacing = Math.abs(labels[1].getAttribute('x') - labels[0].getAttribute('x'));
    let widest = 0;
    for (const label of labels) {
        widest = Math.max(widest, label.getComputedTextLength());
    }

    // The bars end where the lines do, which clip what reaches past them, so the newest label is moved back inside. It is
    // measured without its earlier move, in the layout pixels of the lines, which a scaled canvas draws larger or smaller.
    const newest = labels[labels.length - 1];
    newest.style.transform = '';
    const box = lines.getBoundingClientRect();
    const overflow = (newest.getBoundingClientRect().right - box.right) * (lines.offsetWidth / box.width);
    const move = Math.max(0, Math.ceil(overflow));
    if (move > 0) {
        newest.style.transform = `translateX(${-move}px)`;
    }

    // The move brings the newest label closer to the one shown before it, so the step leaves room for it.
    const step = spacing > 0 ? Math.max(1, Math.ceil((widest + Math.max(barLabelGap, movedBarLabelGap + move)) / spacing)) : labels.length;
    labels.forEach((label, index) => {
        const visibility = (labels.length - 1 - index) % step === 0 ? '' : 'hidden';
        if (label.style.visibility !== visibility) {
            label.style.visibility = visibility;
        }
    });
}

// Sets only a changed value, because setting one changes the style attribute that is observed.
function setProperty(element, name, pixels) {
    const value = `${Math.max(0, Math.round(pixels * 10) / 10)}px`;
    if (element.style.getPropertyValue(name) !== value) {
        element.style.setProperty(name, value);
    }
}

const leftProperty = '--history-chart-plot-left';
const rightProperty = '--history-chart-plot-right';
const readyAttribute = 'data-plot-ready';

// The least space between two labels of the time axis of bars, in pixels.
const barLabelGap = 8;

// The follower that owns the ready attribute and the margins of each view, so a superseded follower that is disposed after
// a newer one started leaves them alone.
const followers = new WeakMap();

// Follows the plot that MudChart draws in the lines. It marks the chart view as ready once MudChart has placed its
// value labels: it draws them left of the chart first, measures them and draws again with room for them, and the view
// hides the chart and its bands until then, so they appear where they stay. With alignBands it also keeps the
// distances of the plot area from the edges of the chart view in two CSS properties of the view, which the bands use
// as their margins. MudChart draws again whenever its size or its labels change, so every redraw is followed. Returns
// a handle that stops it. A view has one follower at a time: the latest replaces an earlier one. The size of a chart that
// MudChart drew at another size than its box is sent to the .NET view, see correctSize.
export function followPlot(lines, alignBands, dotNetView) {
    const view = lines?.parentElement;

    // The element is gone when the chart was removed while this module loaded.
    if (!view) {
        return { dispose: () => { } };
    }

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

    // MudChart can end up drawn at an outdated size: it throttles the sizes it observes, and when a size arrives as the
    // delay ends but before the timer of an earlier one ran, it sends that earlier size last. It would keep the size until
    // its box is resized again, so every size it draws at is compared with the one it has.
    const correctSize = () => {
        // A chart that is not displayed has no size, and its computed size is the percentage of its style.
        const chart = lines.querySelector('svg');
        if (!chart || chart.getBoundingClientRect().width === 0) {
            return;
        }

        const size = getLayoutSize(chart);
        if (size.width >= 1 && size.height >= 1 && !isDrawnAt(chart, size)) {
            // Rounded down as MudChart does. The call fails when the view is disposed meanwhile, which needs no size.
            dotNetView.invokeMethodAsync('OnPlotSizeOutdated', {
                width: Math.floor(size.width),
                height: Math.floor(size.height),
                timestamp: Date.now()
            }).catch(() => { });
        }
    };

    // Blazor replaces the style attribute of the view when its style changes, which drops the properties.
    const changes = new MutationObserver(records => {
        update();
        if (records.some(record => record.attributeName === 'viewBox')) {
            correctSize();
        }
    });
    changes.observe(lines, { subtree: true, childList: true, attributes: true, attributeFilter: ['d', 'viewBox'] });
    changes.observe(view, { attributes: true, attributeFilter: ['style'] });
    const resizes = new ResizeObserver(update);
    resizes.observe(lines);

    const handle = {
        dispose: () => {
            changes.disconnect();
            resizes.disconnect();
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
    correctSize();
    return handle;
}

// The size of the chart in layout pixels, which a scaled canvas does not change, unlike the drawn size. The computed size
// is in layout pixels in every browser, unlike the client size of an svg.
function getLayoutSize(chart) {
    const style = getComputedStyle(chart);
    return { width: parseFloat(style.width), height: parseFloat(style.height) };
}

// Whether the viewBox, which is in layout pixels too, has the size.
function isDrawnAt(chart, size) {
    const viewBox = chart.viewBox.baseVal;
    return !!viewBox && Math.abs(viewBox.width - size.width) <= 1 && Math.abs(viewBox.height - size.height) <= 1;
}

// Whether the chart is drawn at the size of its box with every value label inside it. The first svg is the chart. A
// stacked chart of buckets without a value draws no segment, so its group of series counts as drawn.
function isPlaced(lines) {
    const chart = lines.querySelector('svg');
    if (!chart?.querySelector('.mud-charts-timeseries-series path, .mud-charts-bar-series path, .mud-charts-stackedbar-series')) {
        return false;
    }

    const size = getLayoutSize(chart);
    const box = chart.getBoundingClientRect();
    return size.width > 0 &&
        isDrawnAt(chart, size) &&
        [...chart.querySelectorAll('.mud-charts-yaxis text')]
            .every(text => text.textContent.trim() === '' || text.getBoundingClientRect().left >= box.left - 1);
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

    const step = spacing > 0 ? Math.max(1, Math.ceil((widest + barLabelGap) / spacing)) : labels.length;
    labels.forEach((label, index) => {
        const visibility = (labels.length - 1 - index) % step === 0 ? '' : 'hidden';
        if (label.style.visibility !== visibility) {
            label.style.visibility = visibility;
        }
    });

    // The bars end where the lines do, which clip what reaches past them, so the newest label is moved back inside. It is
    // measured without its earlier move, in the layout pixels of the lines, which a scaled canvas draws larger or smaller.
    const newest = labels[labels.length - 1];
    newest.style.transform = '';
    const box = lines.getBoundingClientRect();
    const overflow = (newest.getBoundingClientRect().right - box.right) * (lines.offsetWidth / box.width);
    if (overflow > 0) {
        newest.style.transform = `translateX(${-Math.ceil(overflow)}px)`;
    }
}

// Sets only a changed value, because setting one changes the style attribute that is observed.
function setProperty(element, name, pixels) {
    const value = `${Math.max(0, Math.round(pixels * 10) / 10)}px`;
    if (element.style.getPropertyValue(name) !== value) {
        element.style.setProperty(name, value);
    }
}

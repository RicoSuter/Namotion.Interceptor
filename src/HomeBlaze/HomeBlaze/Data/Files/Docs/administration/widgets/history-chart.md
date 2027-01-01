---
title: HistoryChart
navTitle: HistoryChart
---

# HistoryChart

Shows the recorded history of properties in one chart: numbers as lines, areas or bars (side by side or stacked) on one value axis, and states as bands below them, with a legend that can show the values. Type name: `HomeBlaze.History.Components.HistoryChart`. Slot blocks: `Series`.

## Arguments

| Argument | Kind of value | Default | Meaning |
|----------|---------------|---------|---------|
| `Range` | A whole number of minutes (`m`), hours (`h`) or days (`d`) up to `365d`, such as `30m`, `48h` or `7d`, or `1y` (365 days) | `24h` | The time span that ends now. With a calendar bucket, also one that `Auto` picks for bars, it starts at the start of a period, see [Buckets](#buckets) |
| `Bucket` | `Auto`, `Raw`, `1s`, `10s`, `60s`, `5m`, `10m`, `15m`, `1h`, `4h`, `6h`, `12h`, `24h`, `day`, `week` or `month` | `Auto` | The interval that one point of a line or one bar stands for, see [Buckets](#buckets) |
| `Aggregation` | `TimeWeightedAverage` (or `Average`), `SampleAverage`, `Minimum`, `Maximum`, `Sum`, `StandardDeviation`, `Last`, `First`, `Count`, `Delta` or `Integral` | Automatic | How the values in a bucket become one point of a line or one bar, see [Aggregations](#aggregations) |
| `Kind` | `Auto`, `Line`, `Area`, `Bar` or `StackedBar` | `Auto` | How the lines are drawn, see [Kinds](#kinds). A band ignores it |
| `ShowValues` | Yes or no | `false` | Labels each bar with its value, or each stack with its total. Only when the chart draws bars, also with `Kind=Auto`, and not with `Compact` |
| `ShowLegendValues` | Yes or no | `false` | Shows a value next to each legend entry and band header: the newest bucket of a line that asks for an aggregation other than `Last`, else the current value, see [Legend](#behavior-and-limits) |
| `AxisMinimum` | Number | None | The value the value axis reaches down to at least, in the unit of the drawn values. Below `AxisMaximum`, and not below 0 with side-by-side bars, see [Axis range](#axis-range) |
| `AxisMaximum` | Number | None | The value the value axis reaches up to at least, in the unit of `AxisMinimum`, see [Axis range](#axis-range) |
| `Height` | Whole number above 0 | `300` | The height of the lines in pixels. The lines fill the width of the chart, and on a narrow screen they get lower to stay at least twice as wide as high |
| `MinHeight` | Whole number above 0 | None | The lowest the lines get in pixels, up to `Height`. In a narrow place, such as a cell of a [GridLayout](grid-layout.md), the lines then stay this high instead of getting as low as half their width |
| `RefreshInterval` | Time span up to a day, for example `00:05:00` | `00:01:00` | How often the chart queries again at most while its values change, see [Refresh](#behavior-and-limits) |
| `Compact` | Yes or no | `false` | Leaves out the numbers of the value axis, the times of the time axis, the grid lines and the tooltips, so the lines or bars fill the whole width. For a small chart whose detail is in the history dialog |

`Range`, `Bucket`, `Aggregation` and `Kind` ignore case.

## Slots

| Slot | Blocks | Holds |
|------|--------|-------|
| `Series` | Any number | One series per block, in the order of the legend. It holds no content |

The arguments of a `Series` block:

| Argument | Kind of value | Default | Meaning |
|----------|---------------|---------|---------|
| `Path` | Path (Number, Boolean or Enum) | None | The [path](basics.md#paths) of the property whose history the series shows. A number is a line or a bar, see [Kinds](#kinds). A boolean, an enum, a text and a number whose state is marked as discrete are a band. The picker offers no text, so type the path of a text. A path to another recorded value, such as a coordinate, shows "not chartable" |
| `Label` | Text | From the property, see [Labels](basics.md#labels) | The label in the legend of the lines or above a band |
| `Color` | Text, a CSS color such as `"#E4572E"`, `teal` or `"rgb(228, 87, 46)"` | The next color of the chart | The color of a line or a bar. Accepted are `#` with 3, 4, 6 or 8 hex digits, a word of letters such as a color name, and `rgb()`, `rgba()`, `hsl()` or `hsla()` with plain numbers; anything else uses the next color of the chart. A word the browser does not know as a color leaves the line without a color. A band ignores it |
| `Aggregation` | Like `Aggregation` of the chart | The aggregation of the chart | The aggregation of this line in place of the one of the chart. A band ignores it |
| `Negate` | Yes or no | `false` | Draws the line or bar with the opposite sign, for example the energy fed into the grid below the axis. The legend value and the history dialog keep the sign as recorded. A band ignores it |

## Samples

The samples show the history of the sample motors `../Pump` and `../Fan` next to this page. A fresh installation has recorded little yet, so these charts start nearly empty and fill in over the following hours.

The speed of both motors in one chart. Neither speed has a unit, so they share the value axis:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart
::: Series Path=../Pump/CurrentSpeed Label="Pump"
::: Series Path=../Fan/CurrentSpeed Label="Fan"
::
~~~~

:: HomeBlaze.History.Components.HistoryChart
::: Series Path=../Pump/CurrentSpeed Label="Pump"
::: Series Path=../Fan/CurrentSpeed Label="Fan"
::

The status of the pump as a band below its speed. With `ShowLegendValues` the band header names the current value on the left, and the states are on the right:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=6h Height=200 ShowLegendValues=true
::: Series Path=../Pump/CurrentSpeed Label="Pump speed"
::: Series Path=../Pump/Status Label="Pump status"
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=6h Height=200 ShowLegendValues=true
::: Series Path=../Pump/CurrentSpeed Label="Pump speed"
::: Series Path=../Pump/Status Label="Pump status"
::

The last hour with a color of its own and a refresh every five minutes at most:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=1h RefreshInterval=00:05:00
::: Series Path=../Fan/Temperature Label="Fan temperature" Color="#E4572E"
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=1h RefreshInterval=00:05:00
::: Series Path=../Fan/Temperature Label="Fan temperature" Color="#E4572E"
::

The highest speed of the pump in each ten minutes of the last six hours, next to its average:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=6h Bucket=10m Aggregation=Maximum Height=200
::: Series Path=../Pump/CurrentSpeed Label="Highest speed"
::: Series Path=../Pump/CurrentSpeed Label="Average speed" Aggregation=TimeWeightedAverage
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=6h Bucket=10m Aggregation=Maximum Height=200
::: Series Path=../Pump/CurrentSpeed Label="Highest speed"
::: Series Path=../Pump/CurrentSpeed Label="Average speed" Aggregation=TimeWeightedAverage
::

The energy that each motor used per day in the last week. `Energy` is a counter in Wh, and `Delta` takes its increase in each day, so the chart draws two bars per day without a `Kind`. The bars are labeled in kWh once a day reaches 1000 Wh:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Height=200
::: Series Path=../Pump/Energy Label="Pump"
::: Series Path=../Fan/Energy Label="Fan"
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Height=200
::: Series Path=../Pump/Energy Label="Pump"
::: Series Path=../Fan/Energy Label="Fan"
::

Energy in both directions per day, one direction below the axis with `Negate`. A grid meter has a counter for each direction, such as `TotalImportedEnergy` and `TotalExportedEnergy`; here the pump stands in for the energy taken and the fan for the energy fed in:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Height=200
::: Series Path=../Pump/Energy Label="Taken"
::: Series Path=../Fan/Energy Label="Fed in" Negate=true
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Height=200
::: Series Path=../Pump/Energy Label="Taken"
::: Series Path=../Fan/Energy Label="Fed in" Negate=true
::

The same energy as one stack per day with `Kind=StackedBar`, the pump at the bottom. `ShowValues` labels each stack with its total:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Kind=StackedBar ShowValues=true Height=200
::: Series Path=../Pump/Energy Label="Pump"
::: Series Path=../Fan/Energy Label="Fan"
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=7d Bucket=day Aggregation=Delta Kind=StackedBar ShowValues=true Height=200
::: Series Path=../Pump/Energy Label="Pump"
::: Series Path=../Fan/Energy Label="Fan"
::

The energy of the pump per hour of the last day, once from its power with `Integral` and once from its energy counter with `Delta`. A device without an energy counter has only the first. The two bars of an hour agree as closely as the power was recorded:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=24h Bucket=1h Height=200
::: Series Path=../Pump/Power Label="From power" Aggregation=Integral
::: Series Path=../Pump/Energy Label="From counter" Aggregation=Delta
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=24h Bucket=1h Height=200
::: Series Path=../Pump/Power Label="From power" Aggregation=Integral
::: Series Path=../Pump/Energy Label="From counter" Aggregation=Delta
::

The temperature of both motors on a value axis from at least 0 to 60 °C, so charts side by side compare at a glance. A hotter motor grows the axis:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=6h AxisMinimum=0 AxisMaximum=60 Height=200
::: Series Path=../Pump/Temperature Label="Pump"
::: Series Path=../Fan/Temperature Label="Fan"
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=6h AxisMinimum=0 AxisMaximum=60 Height=200
::: Series Path=../Pump/Temperature Label="Pump"
::: Series Path=../Fan/Temperature Label="Fan"
::

The power of the pump in the last six hours as an area with `Kind=Area`, filled from its line down to 0:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.History.Components.HistoryChart Range=6h Kind=Area Height=200
::: Series Path=../Pump/Power Label="Pump power"
::
~~~~

:: HomeBlaze.History.Components.HistoryChart Range=6h Kind=Area Height=200
::: Series Path=../Pump/Power Label="Pump power"
::

Three compact charts in a row. A click on a chart opens the history dialog of its series:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.Components.FlowLayout MinWidth=180
::: Item
:::: HomeBlaze.History.Components.HistoryChart Range=1h Height=100 Compact=true
::::: Series Path=../Pump/Temperature Label="Pump"
::: Item
:::: HomeBlaze.History.Components.HistoryChart Range=1h Height=100 Compact=true
::::: Series Path=../Fan/Temperature Label="Fan"
::: Item
:::: HomeBlaze.History.Components.HistoryChart Range=1h Height=100 Compact=true
::::: Series Path=../Pump/CurrentSpeed Label="Pump speed"
::
~~~~

:: HomeBlaze.Components.FlowLayout MinWidth=180
::: Item
:::: HomeBlaze.History.Components.HistoryChart Range=1h Height=100 Compact=true
::::: Series Path=../Pump/Temperature Label="Pump"
::: Item
:::: HomeBlaze.History.Components.HistoryChart Range=1h Height=100 Compact=true
::::: Series Path=../Fan/Temperature Label="Fan"
::: Item
:::: HomeBlaze.History.Components.HistoryChart Range=1h Height=100 Compact=true
::::: Series Path=../Pump/CurrentSpeed Label="Pump speed"
::

## Kinds

A line shows a **total per bucket** when its aggregation is `Delta` of a counter or `Integral` of a power, see [Aggregations](#aggregations). `Kind` decides how the lines are drawn:

| Kind | Draws | Needs |
|------|-------|-------|
| `Auto` | `Bar` when the bucket is not `Raw` and every recorded line shows a total, also while no line is recorded, otherwise `Line`. Bands and series without history do not count, so a series that is not loaded yet changes nothing | Nothing |
| `Line` | One line per series, one point per bucket, also for totals | Nothing |
| `Area` | Lines like `Line`, each filled down to 0 | Nothing |
| `Bar` | One group per bucket with one bar per series | A bucket other than `Raw` and a total on every recorded line, otherwise an error |
| `StackedBar` | One stack per bucket, the first series at the bottom and each next one on top | Like `Bar` |

- **Bars**: The newest bar holds the current period so far and grows with every refresh. The value axis reaches from 0, down as well for a bar below 0, and names the unit scaled to the largest bar or stack, or to the [axis range](#axis-range) where it reaches further, for example kWh for bars in Wh. The tooltip of a bar names its value, its series and its period.
- **Stacks**: Values above 0 reach up from 0 and values below 0, such as those of a negated series, down from it, each side on its own. A segment whose value is 0 or missing is left out. The value axis spans the lowest to the highest stack. The tooltip of a segment also names the total of its stack: all its segments added with their sign.
- **Value labels**: With `ShowValues` every bar and every stack has a label above it, or below it for a value below 0, the same number as its tooltip, also in a bucket without a value, where it reads 0. With `Bar` the label below the lowest bar below 0 can run into the time labels.
- **Areas**: The value axis always includes 0. That suits an amount such as a power, but not a temperature far from 0, whose lines would be squeezed into a small part of the chart. Where areas overlap, the tooltips and clicks of a line and its points still reach it.

## Axis range

`AxisMinimum` and `AxisMaximum` set the range the value axis shows at least, also on a compact chart; the history dialog keeps its own axis. Either one alone is fine: the other end is then the one the chart has without them, which follows the values, except that bars, stacks and areas always reach to 0, and lines in percent stay at 0 or 100, see **Percent** in [Behavior and Limits](#behavior-and-limits).

- **Grows, never clips**: A value outside the range grows the axis to hold it. Bars, stacks and areas still reach to 0, so `AxisMinimum=10` on bars starts at 0, and a negated bar below 0 still reaches down. Side-by-side bars, with `Kind=Bar` or drawn by `Kind=Auto`, reach down only to their lowest bar, so an `AxisMinimum` below 0 is an error there; `Kind=StackedBar` takes it.
- **Unit**: The unit of the drawn values before bars are scaled to a unit such as kW or kWh: the unit the property is recorded in, such as W or °C, the unit times hours with `Integral`, such as Wh for a power in W, no unit with `Count`, and a percent from 0 to 100. Bars in Wh labeled in kWh still take Wh: `AxisMaximum=20000` reaches to 20 kWh, and the axis, the tooltips and the value labels are in kWh even while every bar is below 1000 Wh, with the decimals a small bar needs, such as 0.0035 kWh.

## Buckets

- `Auto` picks a bucket from the range: about 200 points for lines, and at most about 50 bars, in calendar days, weeks or months once a bar spans a day or more.
- `Raw` shows every recorded sample. It has no aggregation and draws lines.
- A fixed bucket must divide the range into fewer than 1000 intervals, for example at least `10s` for `1h`, `1h` for `30d` and `12h` for `1y`, otherwise the chart shows an error. `Auto` never picks more.
- **Calendar buckets**: `day`, `week` (from Monday) and `month` fit every range. They start at midnight in the time zone of the viewer, the one of the browser or the one chosen in the settings, so a day the clocks change is 23 or 25 hours long. The chart shows as many whole periods as the range lasts on average, rounded, up to the current one: `Range=7d Bucket=day` shows today and the six days before it, and `Range=1y Bucket=month` this month and the 11 before it. A range shorter than the period shows the current period. Until the browser has named its time zone the periods are those of UTC, and the chart queries again once it has.
- The bucket applies to lines and bars only. A band always shows the recorded samples.

## Aggregations

- **Automatic**: Without `Aggregation` a line takes the time-weighted average when a history store offers it, and a counter its last value. A band ignores the aggregation, and with `Bucket=Raw` it does not apply.
- **Fallback**: An aggregation that the property or the history stores do not offer, such as `Sum` of a counter, `Delta` of a number that is no counter or `Integral` of a temperature, falls back to the automatic one, with a note in the legend, for example "(Sum not available, shows Last)". This is no error, because stores offer different aggregations. Bars are the exception: when a store lacks the `Delta` or `Integral` that `Auto` or a bar kind draws as bars, the fallback is no total, and the chart shows `Could not load history` with a reason that suggests `Kind=Line`. The history stores of HomeBlaze offer both.
- **Delta**: The increase of a counter in each bucket. It applies only to a property whose `[State]` attribute has `IsCumulative`, such as the energy of a meter. A drop below half of the previous reading counts as a restart from 0, and a smaller drop, such as a meter that steps back a few Wh after a reboot, adds nothing. A span that no history store recorded is bridged, see [Query semantics](../../architecture/design/history.md#query-semantics). A bucket without a known reading has no bar, like one without an increase.
- **Integral**: Each value times how long it held, added up per bucket, so a power in W gives the energy in Wh. It applies to a property in W, kW, VA, var, A, mm/h or km/h, which gives Wh, kWh, VAh, varh, Ah, mm or km. Use it when a device reports its power but no energy counter. A value holds until the next recorded one, so for a power read only every few minutes the `Delta` of an energy counter is more accurate. A span with no known value adds nothing.
- **Samples inside a bucket**: `Minimum`, `Maximum`, `Sum`, `SampleAverage`, `StandardDeviation` and `First` read only the samples recorded inside a bucket and ignore the value held into it. A bucket without a sample is a gap, and the maximum of a bucket can be below its time-weighted average. `Count` is 0 for such a bucket. `Last`, the time-weighted average and `Integral` carry the value held into a bucket, see [Query semantics](../../architecture/design/history.md#query-semantics).

## Behavior and Limits

- **One unit**: All lines share one value axis, so every recorded number series needs the unit of the first one, otherwise the chart shows an error. Put such a series in a second chart. `Count` has no unit, except with `Bucket=Raw`, and `Integral` has the unit times hours, so the `Integral` of a power in W shares a chart with the `Delta` of a counter in Wh but not with the power.
- **Percent**: A percent value is recorded as a fraction from 0 to 1 and drawn times 100, on a value axis from 0 % to 100 % that grows only when a value leaves that range. `AxisMinimum` and `AxisMaximum` take the place of 0 and 100, for example `AxisMaximum=20` draws a load of 3 % to 11 % from 0 % to 20 %. A count of samples stays a count.
- **Small differences**: The value axis steps by at least 1, so values that differ by only a fraction of 1 are drawn nearly flat.
- **States as bands**: A band has a header with its label, its current value with `ShowLegendValues`, and its states. States that do not fit are cut off, and the tooltip of the header names all of them. Below lines a band starts and ends where the lines do, so a change of state sits under its time. A chart without lines names its range below the bands. A state has the same color in every band of a chart, and "Yes" is always blue. A band is queried as recorded samples with the value held when the range starts.
- **"No data" and "(no value)"**: A hatched span "No data" in a band has no known value: no history store recorded it, or nothing was recorded since recording started. "(no value)" is a value recorded as empty. A value never reaches across a span that no store recorded, see [State timeline](../../architecture/design/history.md#state-timeline).
- **Recorded on change**: History is recorded when a value changes, and once when HomeBlaze starts or the device is added. A value that was not reported yet shows "No data" in a band. A 0 or "No" can show it too, until the value first changes.
- **Point limit**: A query returns at most 1000 points of a series. A band, or a line with `Bucket=Raw`, with more samples in the range shows the newest, its legend says "(oldest samples not shown)", and the span before them shows "No data".
- **Gaps in a line**: A span that no history store recorded is a gap. A `Count`, `Sum` or `Integral` bucket recorded for less than 99 % of it is a gap too, rather than a too-low value; for `Integral` a value recorded as empty counts as not recorded. A bucket recorded for at least 99 %, such as a day with a restart of a few seconds, is drawn, and the tooltip of an `Integral` bar names the recorded share, for example "99.98% recorded".
- **Legend**: The legend below the lines lists every line, and the header of each band names its series. A band series without a band, for example one without history, is listed with the lines. With `ShowLegendValues=true` each entry also shows a value:
  - A line that asks for an aggregation other than `Last`, its own `Aggregation` or the one of the chart, shows the value of its newest bucket, which is the current period so far, for example the highest level of today or the energy of today. It is in the unit of the points, so `Integral` of a power shows Wh or kWh, `Delta` of a counter the increase rather than the meter reading, and `Count` a number without a unit. It is the value as recorded, also with `Negate`. It changes only when the chart queries again, see **Refresh**, which with a fixed bucket longer than `RefreshInterval` is once per bucket. It shows "–" until the first query returns and while the newest bucket has no value: a bucket without a sample, for example the highest level of today shortly after midnight while the level has not changed, or a total that was recorded for too little of its bucket.
  - Every other series shows the current value of its property, which follows every change at once: a line without an aggregation of its own or of the chart, a line with `Bucket=Raw` or `Last`, a line whose aggregation falls back to `Last` (see **Fallback** in [Aggregations](#aggregations)), a band, and a series that is not queried, for example one without history.
- **Loading**: The chart has its final height from the moment the page opens, so nothing below it moves while the history loads. The room comes from the series: one area for the lines when a line has history, and one band per state series with history. It stays empty until the lines and bands are drawn in their place, while a legend with `ShowLegendValues` already shows the current values and "–" for the newest buckets. Lines without a point in the range keep their area and say "No data in this range.".
- **Refresh**: The chart queries again at most once per window, and only while one of its values changes. The window is `RefreshInterval`, at least a minute, or a fixed bucket that is longer; a calendar bucket does not lengthen it. A changed series, range or bucket queries at once, and one full window after that query, and after the first one, the chart queries once more for values the history stores did not hold yet. A chart that nobody views costs nothing.
- **Refresh of calendar bars**: Within one period, a refresh reads again only from the period that was still open a few minutes before the previous query, and keeps the older bars. The first query, the first of a new period, and one after a change of the series, the bucket, the time zone, the recorded coverage or to a longer range read the whole range, so a reading that reaches the stores late shows in its bar from the next period on at the latest.
- **No history**: A series whose property is not recorded shows "no history recorded" in the legend, a path that leads nowhere "not found", and without any history store every chartable series "no history store". None of these is an error. Which properties are recorded: see [Recording](../../architecture/design/history.md#recording).
- **Errors**: An unknown `Range`, `Bucket` or `Aggregation`, a fixed `Bucket` too small for the range, a `Height` of 0 or less, a `RefreshInterval` over a day, an `AxisMinimum` or `AxisMaximum` that is not a finite number, an `AxisMinimum` not below `AxisMaximum` or below 0 with side-by-side bars, `ShowValues` without bars or with `Compact`, `Bar` or `StackedBar` without totals, or a line with another unit shows a red alert in place of the chart and its legend, see [Value Widget Errors](../page-errors.md#value-widget-errors). A `Kind` that is no member is rejected by the page itself, see [Page Errors](../page-errors.md). A query that fails shows `Could not load history` with the reason in place of the chart, the legend stays, and the chart tries again with the next refresh.
- **History dialog**: A click on a line or a bar opens the history dialog of its series, a click beside them the one of the first line, and a click on a legend entry or a band header the one of that series. The lines open it with a mouse click only; with the keyboard, the legend entries and band headers are buttons. The history link of a property in the browser opens the same dialog. It shows the one property with its axes and a choice of range, bucket and aggregation, and opens with those of the chart, a band with its range and states. For a range it does not offer, such as `48h`, it opens with the next longer one it does, and with the bucket `Auto` when the one of the chart is too small for that. It offers `Delta` for a counter and `Integral` for a power or another rate with an integral unit. It has no `Kind`: like `Kind=Auto` it draws `Delta` and `Integral` as bars and every other aggregation as a line. A series that is not chartable opens a table of its recorded values. In edit mode a click selects the chart instead.

## Related

- [Basics](basics.md) - Type names, paths and colors
- [Overview](overview.md) - All widgets by group
- [History design](../../architecture/design/history.md) - How history is recorded and queried

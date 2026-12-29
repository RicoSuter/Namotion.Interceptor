---
title: CalculatedValue
navTitle: CalculatedValue
---

# CalculatedValue

Gives a calculation a name, so that a page writes it once and uses its result in many places. It shows nothing itself. Type name: `HomeBlaze.Components.CalculatedValue`. No slot blocks.

## Arguments

| Argument | Kind of value | Default | Meaning |
|----------|---------------|---------|---------|
| `Expression` | Expression | None | The calculation, such as `"(/Solar/East/Power ?? 0) + (/Solar/West/Power ?? 0)"`, written without the double braces. Its language is that of the [conditions and arithmetic](../pages.md#conditions) of a page |
| `Unit` | One of a list | None | The unit of the result, such as `Watt`. Without it the result is shown without a unit, also when the values in the calculation have one |

## Using the Value

The result is the property `Value` of the block, so its path is the name of the block and `/Value`, such as `solar/Value` for a block with the name `solar`. It works everywhere on the page, before and after the block and inside any other block:

- **In text**: `{{ solar/Value }}`, with the [pipes](../pages.md#pipes) and in a condition, such as `{{ solar/Value > 50 | map:show }}`, also in HTML and SVG.
- **In a widget**: as the path of a value widget, such as `Path=solar/Value`, and in the [text arguments](basics.md#text-with-values) and the cases of a [ValueMap](value-map.md).
- **In another calculated value**: in its `Expression`.

## Samples

The average temperature of the two sample motors, used three times: in a sentence, in a tile and as the operand of a second calculation, which is true while the pump is warmer than the average:

<!-- sample: live -->
~~~~markdown
:: HomeBlaze.Components.CalculatedValue#averagetemperature Expression="(../Pump/Temperature + ../Fan/Temperature) / 2" Unit=DegreeCelsius
::

:: HomeBlaze.Components.CalculatedValue#pumpiswarmer Expression="../Pump/Temperature > averagetemperature/Value"
::

The motors have an average temperature of {{ averagetemperature/Value }}. Is the pump the warmer one? {{ pumpiswarmer/Value }}.

:: HomeBlaze.Components.ValueTile Path=averagetemperature/Value Label="Average temperature" Icon=Thermostat
::
~~~~

:: HomeBlaze.Components.CalculatedValue#averagetemperature Expression="(../Pump/Temperature + ../Fan/Temperature) / 2" Unit=DegreeCelsius
::

:: HomeBlaze.Components.CalculatedValue#pumpiswarmer Expression="../Pump/Temperature > averagetemperature/Value"
::

The motors have an average temperature of {{ averagetemperature/Value }}. Is the pump the warmer one? {{ pumpiswarmer/Value }}.

:: HomeBlaze.Components.ValueTile Path=averagetemperature/Value Label="Average temperature" Icon=Thermostat
::

## Rules and Limits

- **Who may add one**: Only the page editor adds, changes or removes a calculated value. The operations **Replace Text** and **Replace Content**, and with them AI agents, keep it as it is, because roles do not limit its reads.
- **Roles do not limit the reads**: The value is the same for every viewer, so who may see the page sees a result of values that their roles may hide. It never reads what the [system rules](../authorization.md#system-rules) hide from virtual subjects, such as the email of a user. Such a value is missing.
- **Paths**: A relative path and the name of a block start at the page, as in the text of the page. An `Expression` takes no pipes, and the names `value` and `subject` are not available in it.
- **Type the path**: The path picker of the editors, the property list of the browser and the tools for agents do not offer the result. A path such as `solar/Value` that you type works.
- **Result**: A number, `true` or `false`, a text, a date or a duration. Only a number is shown with the `Unit`.
- **Missing value**: The value is missing while an operand is missing. Write `(path ?? 0)` for an operand that may be missing, see [Conditions](../pages.md#conditions). A path to a subject and a value with a secret in it give a missing value as well.
- **A mistake**: An empty or wrong `Expression` shows its message in a small red alert where the block stands, such as `Expression: expected a value after '+' at position 9`, and the value is missing. See [Value Widget Errors](../page-errors.md#value-widget-errors).
- **A circle**: Calculated values that use each other in a circle are missing, and each shows the way, such as `Expression: circular: a -> b -> a`. This also holds when the part of the expression with the circle is not needed right now, such as the right side of `??`. A value outside the circle that uses one of them reads a missing value and has no error itself. A circle of more than 8 values shows the error of a long row instead, see the next rule. A circle through another subject, such as a virtual subject that reads the value, is found only while the expression reads that part, and the other subject has its own rule for its value.
- **At most 8 in a row**: A value can use another calculated value that uses another one, up to 8 in a row. A longer row gives a missing value and the error `Expression: uses more than 8 calculated values in a row`, also for each value that uses this one. The longest row counts, also when a part of an expression with it is not needed right now, so the error does not come and go with the values.
- **A row through another subject**: The row goes on where another subject, such as a virtual subject, reads a calculated value. For example, the value `a` reads `/Virtual/House/Total`, a property of a virtual subject that reads the value `b` of this page: `a` and `b` are then two in a row. Such a row counts only while the expression reads the property of the other subject, so its error can come and go.
- **One page, no history**: The value is made for its page and is not recorded, so a [HistoryChart](history-chart.md) has no history of it. For a value with a history, or one for several pages, use a [virtual subject](../virtual-subjects.md).

## Related

- [Markdown Pages](../pages.md#conditions) - The language of expressions
- [ValueMap](value-map.md) - The text, color and icon that a value gets in other widgets
- [Virtual Subjects](../virtual-subjects.md) - Subjects with calculated properties, with a history and for every page
- [Basics](basics.md) - Type names, paths and value widgets
- [Overview](overview.md) - All widgets by group

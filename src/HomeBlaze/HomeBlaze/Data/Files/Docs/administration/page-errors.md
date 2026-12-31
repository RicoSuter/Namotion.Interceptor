---
title: Errors on Markdown Pages
navTitle: Page Errors
---

# Errors on Markdown Pages

This page lists every message that a [markdown page](pages.md) shows in place of a block or of the value of an expression, with its cause and its fix. A block that cannot be shown is replaced by a red box with the line number of the block and a message, and the rest of the page still renders. [Errors](pages.md#errors) on that page has the general rules: what a box replaces and where it stands.

The names, numbers and lines in the messages below are examples.

---

## Colon Line Errors

| Message | Cause | Fix |
|---------|-------|-----|
| `This line of 3 ':' characters closes no block. A closing line needs as many characters as the head line of its block. Open here: line 1 (2 characters).` | A closing line whose number of colons fits no open block. The message lists the open blocks from the outside in | Give the line the number of colons of the block it should close, or remove it |
| `This line of 2 ':' characters closes no block. No block is open here.` | A closing line where no block is open. Often the block ended earlier: a closing line with too few colons closed it, or a head line with as many colons ended it | Remove the line, or give the line that ended the block too early the right number of colons |
| `This line of 2 ':' characters closes no block. A closing line inside a quote or a list item closes no block outside of it.` | A closing line inside a list item or a quote, while a block is open around the list item or quote. The line does not reach that block | Move the line out of the list item or quote |
| `A block is only allowed directly on the page or directly inside another block.` | A widget block or a slot block in a list item, a quote or a style block | Move the block out |

## Head Line Errors

| Message | Cause | Fix |
|---------|-------|-----|
| `'Note:' is not a valid block name.` | The text after the colons is no name. Often a line of text that starts with colons and a letter, or a style block whose braces are not accepted | For text, write a backslash before the first colon. For a block, write a name of letters, digits, `_` and dots |
| `'1st' is not a valid name after '#'.` | The `#name` does not follow the rule for names | Start the name with a letter or `_` and use only letters, digits, `_` and `-` |
| `Expected key=value but found 'Title = Motor'.` | Something after the name is no argument: spaces around the `=`, a space before the `#name`, or a word without `=` | Write each argument as `Key=Value` without spaces, and put a value with spaces in double quotes |
| `Argument 'Title' is set twice.` | The same key stands twice on the head line | Remove one of the two |
| `The value of 'Title' has no closing quote.` | A value starts with a double quote and never ends | Add the closing double quote |
| `Expected a space after the value of 'Title'.` | Something follows the closing double quote directly | Put a space between two arguments |
| `The value of 'Title' contains a quote. Put the whole value in quotes.` | A value without quotes has a double quote in it | Put the value in double quotes and write `\"` for the double quote inside |
| `'value' is reserved for expressions and cannot be the name of a block.` | A block named `#value` or `#subject` | Give the block another name, and change the paths that use it |

## Type Errors

| Message | Cause | Fix |
|---------|-------|-----|
| `Unknown type 'HomeBlaze.Components.Crad'. Use the full type name including the namespace, and check that its plugin has loaded.` | The type does not exist, is misspelled or written in another case, or its plugin is not loaded | Write the full type name as it stands in the `$type` of a JSON file |
| `'Card' is not a type name. A slot block is only allowed directly inside a widget block.` | A name without a dot directly on the page: a type name without its namespace, a slot block outside of a widget, or a line of text like `:: note` | Write the full type name, move the slot block into its widget, or write a backslash before the colons of a text line |
| `The type 'HomeBlaze.Storage.Files.MarkdownFile' cannot be used as a block because it does not implement IConfigurable.` | The type exists but is not made to be configured, so a page cannot create it | Use a type that can be configured |
| `The type 'My.Plugin.DeviceBase' cannot be created because it is abstract, an interface or an open generic type.` | The type is a base for other types and not a type of its own | Use one of the types that are built on it |
| `The type 'My.Plugin.Device' could not be created. It must be a registered configurable subject type.` | The type could not be created by HomeBlaze | Check that the plugin of the type is loaded |
| `The type 'My.Plugin.Device' could not be created or updated: Connection refused` | The subject failed while it was created or configured. The text after the colon is the message of the failure | Fix the configuration that the message is about, and read the log for details |

## Configuration Errors

| Message | Cause | Fix |
|---------|-------|-----|
| `Card has no configuration property 'Titel'. Available: AspectRatio, Color, Elevation, Height, Href, Icon, IconColor, Image, Outlined, Subtitle, TextColor, Title.` | The key of an argument, or a name at the top level of the `json` block, is no configuration property of the type | Use one of the names that the message lists |
| `Card has no configuration property 'title'. Did you mean 'Title'? Available: AspectRatio, Color, Elevation, Height, Href, Icon, IconColor, Image, Outlined, Subtitle, TextColor, Title.` | The key differs from the name of a property only in upper and lower case, for example because it was copied from a JSON file | Write the name that the message suggests |
| `ValueList has no configuration properties, so 'Label' cannot be set.` | An argument, or a name at the top level of the `json` block, on a type that has no configuration at all | Remove it. The label of a row belongs on its `Value` block |
| `'fast' is not a valid value for 'TargetSpeed'. Expected a value of type Int32.` | The value of an argument, or a single value at the top level of the `json` block, does not fit the property | Write a value of the kind that the property takes, see [Values](pages.md#values) |
| `The value of 'Zones' in the json block cannot be read at Zones[1].Sensor: Read unrecognized type discriminator id 'My.Plugin.Sensr'.` | A list or an object at the top level of the `json` block cannot be read. The message names the place inside the value where the reader of the JSON stopped, when the mistake is inside the value, and goes on with what the reader found. Here `Zones` is a list, and the `$type` of the subject that its second entry holds as `Sensor` names no type | Fix the value at the place that the message names |
| `The value of 'Zones' in the json block cannot be read at Zones[0].Sensor: A subject in the json block needs a '$type' with its full type name, as the first name in its braces.` | A subject inside a value of the `json` block has no `$type`, or its `$type` stands after another name. The message names the place of that subject | Write `"$type"` with the full type name as the first name of that subject |
| `'Cells' is written as blocks on a page: one 'Cell' block per value inside this block.` | An argument, or a name at the top level of the `json` block, is the property of a slot that takes any number of blocks, like `Cells` of a `GridLayout` and `Nodes` of a `CanvasLayout`. On a page a slot is filled by blocks and not by configuration. An empty list in the `json` block is no error: it is ignored, and the next save of the block leaves it out | Write one block of the name that the message gives for each value, inside the block of the widget. For cells and nodes see [GridLayout](widgets/grid-layout.md) and [CanvasLayout](widgets/canvas-layout.md) |
| `'Footer' is written as a block on a page: a 'Footer' block inside this block.` | The same for the property of a slot that takes one block, like `Footer` of a `Card` | Write the slot block inside the block of the widget and put the content into it |
| `'Child' is the content of the block on a page, so it cannot be set as configuration.` | An argument, or a name at the top level of the `json` block, is the property of the default slot, like `Child` of a `Cell` or a `Node` and `Content` of a `Card` | Remove it and write the content inside the block |
| `The json block must contain a valid JSON object without duplicate keys.` | The `json` block is no valid JSON, is empty, or has a name twice. The message goes on with what the reader of the JSON found and where | Fix the JSON |
| `The json block must contain a JSON object.` | The `json` block holds a list or a single value | Write an object in braces with the property names in it |

## Slot and Name Errors

| Message | Cause | Fix |
|---------|-------|-----|
| `Motor has no default slot, so it cannot have content.` | Content in a widget block whose type takes none, or content outside of the slot blocks of a layout, like `Item`, `Tab` and `Cell` | Move the content out of the block, or into a slot block |
| `Widget has no default slot, so it cannot have content. The content is inside this block because the block is still open there. A closing line ':::' before the content ends the block.` | The same content, in a block that has no closing line and no slot block after the content. Everything after its head line belongs to it up to the next head line with as many colons or fewer, so most often the closing line before a text was forgotten | Write the closing line that the message shows before the content, see [When a Closing Line Is Needed](pages.md#when-a-closing-line-is-needed) |
| `This block has as many ':' characters as the slot block 'Item' at line 2, so it is not inside that block but directly inside FlowLayout, which has no default slot. Write '::::' here to put it inside 'Item'.` | A widget block in a layout whose head line has no more colons than the slot block before it, like an `Item` or a `Cell`. The head line ended that slot block, so the widget block stands beside it. With fewer colons the message says so, and for a block with a closing line it says "here and on its closing line" | Write the colons that the message shows on the head line of the widget block |
| `Motor has no slots, so 'Footer' cannot be used inside it.` | A slot block in a widget that has no slots | Remove the slot block |
| `Card has no slot 'Footr'. Available: Content, Footer, HeaderRight.` | The widget has no slot of that name. Also a type name without its namespace inside a widget | Use one of the names that the message lists, or write the full type name |
| `'Footer' is not a slot at this position. A slot block must be directly inside the widget that declares it.` | A slot block inside another slot block | Move the slot block directly into its widget block |
| `The slot 'Footer' takes one block, but there are 2.` | A second block for a slot that takes one | Remove one of them, or put both contents into one block |
| `The slot 'Footer' holds content only and takes no arguments, name or json block.` | Arguments, a `#name` or a `json` block on a slot block that only holds content | Remove them |
| `The slot 'Content' is filled by a block and by loose content.` | The default slot has a slot block with its name, and the widget block has other content as well | Move all the content into the slot block, or remove the slot block lines |
| `The name 'mymotor' is used twice on this page.` | Two blocks with the same `#name`. The first one keeps the name. A name can also collide with the internal key of a block without a name, which is its short type name, `_` and a number, like `Card_3` | Give one of the blocks another name |

## Expression Errors

An expression with a mistake does not take a block down. The page shows the message in red in place of the value, and the rest of the page is shown as usual.

| Message | Cause | Fix |
|---------|-------|-----|
| `Unknown pipe 'rounded'` | The pipe at the end of an expression is none of `display`, `raw`, `unit` and `map`, like `{{ motor/Speed \| rounded }}`. The message shows the pipe as written | Use `display`, `raw`, `unit:name` or `map:name`, or write no pipe, see [Pipes](pages.md#pipes) |
| `The pipe 'raw' takes no arguments` | A pipe with an argument after a colon, like `{{ motor/Speed \| raw:2 }}` | Remove the colon and the argument |
| `expected ')' at position 16` | A mistake in an expression: a parenthesis, a quote, an operator or a value is missing or in the wrong place. The position counts the characters of the expression from 0 | Correct the expression at that position, see [Conditions](pages.md#conditions) |
| `use '==' for equality at position 12` | A single `=` in a comparison | Write `==` |
| `put a space after '-' at position 2` | An operator directly before a value, like `{{ a -5 }}`, which reads as the number `-5` after `a` | Put a space after the operator, like `a - 5` |
| `put a space before '-' at position 1` | An operator directly after a path, like `{{ a- b }}`, which makes it part of the path `a-` | Put a space before the operator, like `a - b` |
| `use '??' for a fallback value at position 2` | A single `?`, like `{{ a ? 0 }}` | Write `??`, like `a ?? 0` |
| `put parentheses around the '??' fallback at position 2` | A `??` next to a comparison, `and`, `or` or `not`, like `{{ a ?? 0 > 5 }}` | Put the fallback in parentheses, like `(a ?? 0) > 5` |
| `unknown function 'average' at position 0` | A name directly followed by `(` that is none of `min`, `max` and `round` | Use `min`, `max` or `round`. For a path before a parenthesis, put an operator between them, like `Total * (5)`, because a space alone, as in `Total (5)`, gives `unexpected '('`. When `(` is part of a name, percent-encode it as `%28`, see [Limitations](paths.md#limitations) |
| `'max' takes two or more arguments at position 0` | `min` or `max` with one argument or none, like `{{ max(a) }}` | Give two or more arguments divided by commas, like `max(0, a)` |
| `'round' takes one or two arguments at position 0` | `round` without an argument or with more than two | Give the number and, if wanted, the decimals, like `round(a, 1)` |
| `the digits of 'round' must be a whole number from 0 to 10 at position 9` | The second argument of `round` is a path, a negative number, a number with a fraction or one above 10, like `{{ round(a, 1.5) }}` | Write a whole number from 0 to 10, like `round(a, 1)` |
| `invalid duration '5M' at position 11` | A duration with an unknown or upper-case unit, or with units that are not from the largest to the smallest | Write the units `d`, `h`, `m`, `s` and `ms` in lower case and in this order, like `1h30m` |
| `duration out of range '10675200d' at position 11` | A duration longer than about 29,000 years. A number too large for a computer, like `1e999`, gives `number out of range` | Write a smaller value |
| `The pipe 'map' takes the name of a value map, such as map:wallbox` | The pipe `map` without a name, or with more than one | Write `map:` and the name of the map |
| `The pipe 'unit' takes the name of a unit, such as unit:Watt` | The pipe `unit` alone, like `{{ motor/Power \| unit }}`, or with more than one name | Write `unit:` and the name of the unit |
| `expected an argument after ':' at position 19` | A pipe with a colon and no name directly after it, like `{{ motor/Power \| unit: }}`, or with a space after the colon, like `{{ motor/Power \| unit: Watt }}` | Write the name directly after the colon, like `unit:Watt` |
| `Unknown unit 'kW': write Kilowatt` | The text after `unit:` is the symbol of a unit and not its name. For a text that is no symbol either, like `Knots`, a number or `Default`, the message ends with `write the name of a unit, such as Watt` | Write the name, see the list "Available units" in [State Properties](../development/building-subjects/properties.md#state-properties) |
| `'HexColor' is not a unit of a number` | The pipe `unit` with `HexColor`, which is the unit of a color | Remove the pipe |
| `'value' is not available in the text of a page` | The text of a page uses `value` or `subject`, which are reserved for the values that widgets give their expressions | Write the path of the property |
| `The pipe 'map' must be the first pipe` | The pipe `map` stands after another pipe, like `{{ motor/Status \| raw \| map:motorstate }}`. The map reads the value itself, which a pipe before it has already turned into text | Write `map` first, or remove the pipes before it |
| `The pipe 'unit' must be the first pipe` | The pipe `unit` stands after another pipe, like `{{ motor/Speed \| raw \| unit:Hertz }}`. It reads the number itself, which a pipe before it has already turned into text | Write `unit` first, or remove the pipes before it |
| `expression is longer than 1000 characters at position 1000` | An expression is longer than 1000 characters. In a text with expressions between double braces, the position counts inside the braces of that expression | Shorten the expression, see [Expression Limits](pages.md#expression-limits) |
| `expression is nested too deeply at position 32` | An expression nests more than 32 levels of parentheses, `not` and negations with `-`. In a text with expressions between double braces, the position counts inside the braces of that expression | Flatten the expression, see [Expression Limits](pages.md#expression-limits) |

A pipe `map` with a name that leads to no value map shows `Cannot resolve map: name` as the text of the expression, and a map with a mistake shows its message there, one of the map messages of [Value Widget Errors](#value-widget-errors).

A pipe `unit` shows these messages as the text of the expression, since they depend on the value:

| Message | Cause | Fix |
|---------|-------|-----|
| `The pipe 'unit' needs a number` | The value is no number, such as a text, a boolean, a date or a duration | Remove the pipe |
| `The value already has the unit Watt` | The value comes from a property that has another unit than the pipe, like `{{ motor/Power \| unit:Kilowatt }}` | Remove the pipe, since the formatted value scales the unit where it can, or write the unit of the property. To always show kW, calculate the number and write the unit after the expression, like `{{ motor/Power / 1000 }} kW` |

## Value Widget Errors

A map that cannot be found, or an argument that a widget cannot use, does not take a block down either. The widget shows the message in a small red alert in its place, without a line number, and the rest of the page is shown as usual. A widget shows one error at a time: that of its map or of its other arguments first, then that of its `Label` or `Title`, then that of its `Subtitle`.

| Message | Cause | Fix |
|---------|-------|-----|
| `Cannot resolve map: motorstat` | The `Map` of a `ValueList` row, a `ValueTile`, an `Indicator`, a `Select`, a `Switch`, a `Control`, a `Gauge` or a `Column` of a `SubjectTable` leads to no subject, or to a subject that is no `ValueMap`. The message shows the map as written | Check the name or the path in `Map`. The name is that of the block of the map, and a map on another page is reached through that page, see [ValueMap](widgets/value-map.md) |
| `Unknown color 'purple': use a theme color like Success or Surface 30%, or a CSS color like #ffffff80` | The `Color` or the `TextColor` of a case of the `ValueMap` that the widget refers to is neither a theme color nor a CSS color of an allowed form. Every widget with this map shows it, also while no value matches that case. A `Card` shows it in its place when its `Color` or its `TextColor` is no such color. The message shows the color as written | Use a theme color name or one of the CSS color forms that [Colors](widgets/basics.md#colors) lists, in double quotes, like `Color="#ffffff80"` |
| `Case 2, When: expected a value after '>' at position 7` | The condition of the second case of the map has a mistake; the rest of the message is that of an expression. Every widget with this map shows it | Correct the condition, see [Conditions](widgets/value-map.md#conditions) |
| `Case 2, Text: Unknown pipe 'rounded'` | The text of the second case has an expression with a mistake, or a pipe other than `display`, `raw` and `unit` | Correct the expression in the text |
| `Case 2, Text: The pipe 'map' cannot be used in the text of a case` | The text of the second case has an expression with the pipe `map`, which a case cannot use so that a map cannot reach itself | Remove the pipe `map` from the text |
| `Case 2, Text: '{{' is not closed at position 4` | The text of the second case has a `{{` without a closing `}}`. The message shows where the `{{` stands in the text | Close the expression with `}}`, or remove the `{{` |
| `Case 2, When: A condition takes no pipes` | The condition of the second case has a pipe, like `value > 5 \| raw` | Remove the pipe |
| `Case 2, When: 'value' has no members: write subject/... to read a property of its subject` | The condition or the text of the second case has a path into `value`, like `value/IsCharging`. `value` is the value itself and has no properties | Write `subject/` and the name of the property, like `subject/IsCharging` |
| `Case 2, When: expected a name after 'subject/'` | A path in the condition or the text of the second case is `subject/` and nothing after it | Write the name of a property after the slash, or write `subject` alone |
| `Case 2, When: a path starts at the subject and cannot start with '/'` | A path in the condition or the text of the second case has two slashes after `subject`, like `subject//IsCharging` | Write one slash |
| `Case 2, When: expression is longer than 1000 characters at position 1000` | The condition, or an expression in the text, of the second case is longer than 1000 characters, or nests more than 32 levels (`expression is nested too deeply`). The position of an expression in a text counts inside its braces | Shorten or flatten the expression, see [Expression Limits](pages.md#expression-limits) |
| `Case 1 has no Value and no When, so it matches every value and the cases after it never match. Make it the last case.` | A default case stands before other cases | Move it to the end, or give it a `Value` or a `When` |
| `Label: expected a value after '>' at position 7` | An expression in the `Label`, `Title` or `Subtitle` of a widget has a mistake, or a pipe other than `display`, `raw`, `unit` and `map`. The message starts with the argument; the rest is that of an expression | Correct the expression, see [Text with Values](widgets/basics.md#text-with-values) |
| `Title: 'subject' is not available in a widget without a Path` | The title or the subtitle of a card uses `value` or `subject`, which only a widget with a `Path` has | Write a path from the page, such as `../Pump/Status` |
| `Label: 'value' has no members: write subject/... to read a property of its subject` | The text of a widget has a path into `value`, like `{{ value/IsCharging }}`. The messages about `subject/` and `subject//` above apply to the text of a widget too, with the name of the argument in front | Write `subject/` and the name of the property, like `{{ subject/IsCharging }}` |
| `Needs an Expression: a calculation such as ../Meter/Power * 2` | A `CalculatedValue` has no `Expression` | Write the calculation, see [CalculatedValue](widgets/calculated-value.md) |
| `Expression: expected a value after '+' at position 9` | The `Expression` of a `CalculatedValue` has a mistake, a pipe (`A calculated value takes no pipes`) or the name `value` or `subject` (`'value' is not available in a calculated value`). The block shows it where it stands, also on a viewed page | Correct the expression. A pipe belongs where the value is used, such as `{{ solar/Value \| raw }}` |
| `Expression: circular: a -> b -> a` | A `CalculatedValue` uses itself, directly or through the ones that the message names | Remove one of the paths from its expression, see [CalculatedValue](widgets/calculated-value.md#rules-and-limits) |
| `Expression: uses more than 8 calculated values in a row` | A `CalculatedValue` uses one that uses another one, and so on, and with the first one these are more than 8, or they form a circle of more than 8 | Write a part of the row as one expression, or calculate it in a [virtual subject](virtual-subjects.md). In a circle, remove one of the paths from an expression, see [CalculatedValue](widgets/calculated-value.md#rules-and-limits) |
| `On needs an operation without input: pump/SetTargetSpeed` | `On` of a `Switch` leads to an operation with a parameter that needs input. `Off` gives the same message with its own name. The message shows the path as written | Use an operation whose parameters need no input, see [Switch](widgets/switch.md) |
| `Needs a range: set Minimum and Maximum` | A `Slider`, a `Gauge` or a `Progress` of a number finds no end of its range, neither in its arguments nor on its property, see [Ranges](widgets/basics.md#ranges) | Set `Minimum` and `Maximum` on the block |
| `Maximum must be above Minimum: 0.8 to 0.2` | The range of a `Slider`, a `Gauge` or a `Progress` is empty or reversed, from its arguments or from the attributes of its property, see [Ranges](widgets/basics.md#ranges). The message shows the minimum and the maximum it found | Set a `Maximum` above the `Minimum` |
| `Step must be above 0: 0` | The `Step` of a `Slider` is 0 or less. The message shows the step as written | Set a step above 0, or remove `Step` for the default |
| `Step must be a whole number for a whole number property: 0.5` | A `Slider` of a property that holds whole numbers has a `Step` with a fraction | Use a whole number, or remove `Step` for the default of 1 |
| `Height must be above 0: 0` | The `Height` of a `Card` or a `HistoryChart` is 0 or less. The message shows the height as written | Set a height above 0, or remove `Height`: a card is then as high as its content, see [Card](widgets/card.md), and the lines of a chart 300 pixels high, see [HistoryChart](widgets/history-chart.md) |
| `AspectRatio must look like 4:3: wide` | The `AspectRatio` of a `Card` is not two numbers above 0 with a colon between them. The message shows the value as written | Write the width and the height as `W:H`, for example `4:3` |
| `CellAspectRatio must look like 1:1: wide` | The `CellAspectRatio` of a `GridLayout` is not two numbers above 0 with a colon between them. The message shows the value as written | Write the width and the height as `W:H`, for example `1:1`, or remove `CellAspectRatio`, see [GridLayout](widgets/grid-layout.md) |
| `Width must be above 0: 0` | The `Width` of a `CanvasLayout` is 0 or less. The message shows the width as written | Set a width above 0, or remove `Width` for the right edge of the rightmost node, see [CanvasLayout](widgets/canvas-layout.md) |
| `MinWidth must be above 0: 0` | The `MinWidth` of a `CanvasLayout` is 0 or less. The message shows the value as written | Set a width above 0, or remove `MinWidth`, so that the canvas always fits the width, see [CanvasLayout](widgets/canvas-layout.md) |
| `MaxWidth must be above 0: 0` | The `MaxWidth` of a `CanvasLayout` is 0 or less. The message shows the value as written | Set a width above 0, or remove `MaxWidth`, so that the canvas always fits the width, see [CanvasLayout](widgets/canvas-layout.md) |
| `MaxWidth must not be below MinWidth: 600` | The `MaxWidth` of a `CanvasLayout` is below its `MinWidth`. The message shows the largest width as written | Set `MaxWidth` to at least `MinWidth`, or remove one of them, see [CanvasLayout](widgets/canvas-layout.md) |
| `Cannot select a value of the flags enum MotorFeatures` | The property of a `Select` holds an enum whose values combine as flags. The message shows the name of the enum | Show the value with a value widget instead, see [Select](widgets/select.md) |
| `Needs a Source: a folder or a property that holds subjects` | A `SubjectTable` has no `Source` | Set `Source` to a folder, a page or a property that holds subjects, see [SubjectTable](widgets/subject-table.md) |
| `Cannot list subjects of: ../Motors` | The `Source` of a `SubjectTable` leads nowhere, to a subject that is no folder or page, or to a property that holds no subjects. The message shows the source as written | Check the path in `Source`. A path to a folder or a page lists what it holds, a path to a property lists its subjects |
| `Unknown range '2w': use a number of minutes, hours or days up to 365d, such as 30m, 48h or 7d` | The `Range` of a `HistoryChart` is not a whole number above 0 followed by `m`, `h` or `d`, nor `1y`, or is longer than 365 days. The message shows the range as written | Write the range like one of the examples, or remove `Range` for `24h`, see [HistoryChart](widgets/history-chart.md) |
| `Unknown bucket '2m': use one of Auto, Raw, 1s, 10s, 60s, 5m, 10m, 15m, 1h, 4h, 6h, 12h, 24h, day, week, month` | The `Bucket` of a `HistoryChart` is none of the listed values. The message shows the bucket as written | Use one of the listed values, or remove `Bucket` for `Auto` |
| `Unknown aggregation 'Median': use one of TimeWeightedAverage, Average, SampleAverage, Minimum, Maximum, Sum, StandardDeviation, Last, First, Count, Delta, Integral` | The `Aggregation` of a `HistoryChart` or of one of its `Series` blocks is none of the listed values. The message shows the aggregation as written, and for a series also its label | Use one of the listed values, or remove `Aggregation` for the automatic choice, see [HistoryChart](widgets/history-chart.md) |
| `Bucket '1s' is too small for range '1h': use 10s or more, or Auto` | The fixed `Bucket` of a `HistoryChart` divides its `Range` into 1000 intervals or more. The message names the smallest bucket that fits | Use the named bucket or a larger one, or `Auto`, see [HistoryChart](widgets/history-chart.md) |
| `RefreshInterval '2.00:00:00' is too long: use at most 1.00:00:00` | The `RefreshInterval` of a `HistoryChart` is longer than a day | Use a time span up to a day, or remove `RefreshInterval` for a minute, see [HistoryChart](widgets/history-chart.md) |
| `AxisMinimum 50 must be below AxisMaximum 20` | The `AxisMinimum` of a `HistoryChart` is not below its `AxisMaximum`. The message shows both | Swap the two, or remove one of them, see [HistoryChart](widgets/history-chart.md#axis-range) |
| `AxisMaximum must be a finite number: Infinity` | The `AxisMinimum` or `AxisMaximum` of a `HistoryChart` is `NaN` or infinite. The message names the argument | Use a plain number, or remove the argument |
| `AxisMinimum below 0 does not apply to Kind=Bar, whose axis reaches down only to its lowest bar: use Kind=StackedBar or an AxisMinimum of 0 or more` | A `HistoryChart` that draws side-by-side bars, with `Kind=Bar` or with `Kind=Auto`, has an `AxisMinimum` below 0. With `Kind=Auto` the message says "side-by-side bars, which Kind=Auto draws here" | Use `Kind=StackedBar`, which reaches down to it, or an `AxisMinimum` of 0 or more, see [HistoryChart](widgets/history-chart.md#axis-range) |
| `ShowValues needs Kind=Bar or Kind=StackedBar, not Kind=Line` | A `HistoryChart` has `ShowValues` but `Kind=Line` or `Kind=Area`, which have no value labels. The message shows the kind | Set `Kind=Bar` or `Kind=StackedBar`, or remove `ShowValues`. Removing `Kind` helps only when every recorded line shows a total, `Delta` of a counter or `Integral` of a power, see [HistoryChart](widgets/history-chart.md#kinds) |
| `ShowValues needs bars, and Kind=Auto draws lines: use Delta for a counter or Integral for a power on every line, and a bucket other than Raw` | A `HistoryChart` without a `Kind` or with `Kind=Auto` has `ShowValues`, but draws lines because the bucket is `Raw` or a recorded line shows no total. A series that is not found or not recorded does not count | Give every line `Delta` of a counter or `Integral` of a power and a bucket other than `Raw`, or remove `ShowValues`, see [HistoryChart](widgets/history-chart.md#kinds) |
| `ShowValues does not apply to a Compact chart, which leaves out all numbers` | A `HistoryChart` has both `ShowValues` and `Compact` | Remove one of them |
| `Kind 'Bar' needs a bucket other than Raw: use Auto, a size or a calendar period, or Kind=Line` | A `HistoryChart` with `Kind=Bar` or `Kind=StackedBar` has `Bucket=Raw`, which has no totals per bucket. The message shows the kind | Use another bucket, or draw lines with `Kind=Line` or without `Kind`, see [HistoryChart](widgets/history-chart.md) |
| `Series 'Pump speed' shows Maximum, which Kind 'Bar' cannot draw: use Delta for a counter or Integral for a power, or Kind=Line` | A recorded number series of a `HistoryChart` with `Kind=Bar` or `Kind=StackedBar` shows no total: its aggregation is neither `Delta` of a counter nor `Integral` of a power. Without an aggregation the message says "the automatic aggregation" | Set `Aggregation=Delta` for a counter or `Aggregation=Integral` for a power, or show the series in a chart of lines, see [HistoryChart](widgets/history-chart.md) |
| `Series 'Fan temperature' (°C) has another unit than 'Pump' (no unit): show it in a second chart` | A recorded number series of a `HistoryChart` has another unit than its first recorded number series. A series with the aggregation `Count` counts samples and has no unit; the message calls it a count | Put the series in a second chart, see [HistoryChart](widgets/history-chart.md) |
| `From must be one of Xs, Sm, Md, Lg, Xl, Xxl: SmAndUp` | The `From` of a `Responsive` is a combined breakpoint of MudBlazor, such as `SmAndUp`, `None` or `Always`. `To` gives the same message with its own name. The message shows the breakpoint | Use one of the listed breakpoints, see [Responsive](widgets/responsive.md) |
| `From must not be after To: Lg to Sm` | The `From` of a `Responsive` is a larger breakpoint than its `To`, so no width shows the content. The message shows both | Swap them, or set `From` to the smallest and `To` to the largest breakpoint that shows the content |

## Other Messages

| Message | Cause | Fix |
|---------|-------|-----|
| `The subject(name) fence is no longer supported. Write the subject as a block: a line with :: Full.Type.Name#name key=value, then a closing :: line.` | The page has a fenced code block with the language `subject(name)`, which held a subject as JSON. A page does not create a subject from it | Write the subject as a block, see [Blocks](pages.md#blocks). The keys of its arguments are the property names, like `TargetSpeed` |
| A message that starts with the short type name and a colon, like `Gauge: the slot 'Content' needs a setter.` | The widget type declares its slots in a way that cannot be used | This is a mistake in the code of the widget, see [Building Custom Subjects](../development/building-subjects/content-slots.md#rules-for-a-slot-property) |

## Mistakes That Show No Box

A head line ends the blocks before it that have as many colons or more, and a block without a closing line takes everything up to the line that ends it. Three mistakes are therefore not reported as what they are: the page shows a block or a text at the wrong place, and no box says why. [Closing and Nesting](pages.md#closing-and-nesting) has a sample of each.

| Mistake | What the page shows | Fix |
|---------|---------------------|-----|
| One colon too few on a block inside a card, like a motor with two colons in a card with two colons | The head line of the block ends the card, so the block is shown below the card and not in it. A closing line that was written for the card then closes the block and gives no box. When the block has a closing line of its own as well, the line of the card finds no open block and gets a box | Give the block one colon more than the card |
| A closing line that is forgotten before a text, when the block that is still open takes content | The text is shown inside that block, for example in the card above it | Write the closing line of the block before the text |
| A line of text that starts with two colons and a word, like `:: note that the pump is new` | The line is read as a head line. It gets a box for what it lacks as a head line, and it ends the blocks before it that have as many colons or more. No box says that these blocks ended there, and the box of the line hides the text up to the line that ends it | Write a backslash before the first colon: `\:: note that the pump is new` |

## Notices That Are No Errors

These notices are no error boxes. They come from a widget while it is shown:

| Notice | Cause |
|--------|-------|
| `Cannot resolve path` | The `Path` of a `Widget` block leads to no subject |
| `Cannot show path` | The `Path` of a `Widget` block leads to the widget itself or to a block that contains it |
| `No Widget component for` | The type of the block, or of the subject that a `Widget` shows, has no widget |
| `(oldest samples not shown)` in the legend of a `HistoryChart` | A band or a raw line of the chart has more recorded samples in its range than a query returns, 1000. The chart shows the newest, see [HistoryChart](widgets/history-chart.md#behavior-and-limits) |
| A dash in place of a value | The `Path` of a `ValueList` row, a `ValueTile`, an `Indicator`, a `Progress` or a `Gauge` leads nowhere, the `Property` of a `SubjectTable` column is not a property of the row, or the value is not set. The path is the tooltip of the dash, or for a `SubjectTable` column the name of the property, see [Missing Values](widgets/basics.md#missing-values). A `Progress` shows it also for a value that is no number |

---

## Related Documentation

- [Markdown Pages](pages.md) - The syntax of pages: expressions, blocks, slots and the `json` block
- [Widgets](widgets/overview.md) - Every widget for pages, each with a page of its own
- [Building Custom Subjects](../development/building-subjects/content-slots.md#rules-for-a-slot-property) - The rules for the slots of a widget type

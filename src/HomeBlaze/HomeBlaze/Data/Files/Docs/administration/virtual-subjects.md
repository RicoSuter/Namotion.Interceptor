---
title: Virtual Subjects
navTitle: Virtual Subjects
---

# Virtual Subjects

A virtual subject has properties that come from other subjects instead of a device. Each property is an **expression**, read-only and calculated again whenever a value it reads changes, or a **binding**, which reads another property and writes through to it. Use one to gather the values of a few devices in one place, to compute a value such as a share or a sum, or to give a value your own name and unit. For values from a URL that answers JSON, use an [HTTP subject](http-subjects.md), which has the same entries plus JSON properties and dictionaries.

## Quick start

Create a subject of the type **Virtual subject**, add a property, and give it an expression such as `/Devices/Inverter/Power / /Devices/Meter/Power`. The value shows as soon as the subject is saved. Choose **Binding** instead to read and write a property of another subject under a new name. The file `Demo/PumpOverview` in the development data shows a binding and an expression.

## The editor

Edit a virtual subject in the subject edit dialog, with the pencil on the subject panel in the Browser.

- **Tabs.** **General** holds the title. **Properties** shows a tree of the properties, nested subjects and attributes on the left and the details of the selected entry on the right.
- **Adding entries.** **Property** and **Subject** below the tree add an entry to the selected node, which the line above them names. The first node is the subject itself: select it to add top-level entries.
- **Details.** The header names the selected entry and what it is and where it sits, such as **Property in Internet** or **Attribute of Power**, next to **Delete**, and stays in view while the fields scroll.
- **Binding or expression.** For a binding, a path picker chooses the target, and **Use type and unit** takes over the data type and unit of the target once; when the target is state, it also makes the entry state and takes the title of the target when the entry has none. The **State** checkbox makes a property state and shows the state fields (title, unit, position and so on).
- **Problems.** The tree marks entries with problems, and each tab shows how many it holds. A problem of the selected entry shows under its field, such as the name or the expression, or under the name when it is about the whole entry. The error icon at the end of the row of tabs shows the number of all problems and lists them; selecting one opens its tab and selects the entry. **Save** is disabled while there are problems.
- **Narrow screens.** The details follow below the tree, and on a phone the error icon shows without the number.

## The configuration

A virtual subject is stored as a JSON file. Its `properties` are a tree in which each entry is exactly one of these:

| Entry | Has | Becomes |
|---|---|---|
| Expression property | `expression` and `dataType` | A read-only property, calculated again when a value it reads changes |
| Binding property | `path` and `dataType` | A property that reads the target and writes through to it |
| Nested subject | `properties` | A subject with entries of its own |

Every property can also have `state` and `attributes`:

```json
{
  "$type": "HomeBlaze.Virtual.VirtualSubject",
  "title": "Solar",
  "properties": {
    "Pv": {
      "properties": {
        "Power": {
          "path": "/Devices/Inverter/Power",
          "dataType": "Number",
          "state": { "title": "PV power", "unit": "Watt" },
          "attributes": {
            "Maximum": { "expression": "10000", "dataType": "Number" }
          }
        },
        "Share": {
          "expression": "Power / /Devices/Meter/Power",
          "dataType": "Number",
          "state": { "title": "PV share", "unit": "Percent" }
        }
      }
    }
  }
}
```

This gives `Solar/Pv/Power`, `Solar/Pv/Share` and the attribute `Solar/Pv/Power@Maximum`. There are no shorthands. The unit `Percent` is a fraction from 0 to 1 that HomeBlaze shows times 100, so `Share` does not multiply by 100 itself.

## Data types

| `dataType` | Value |
|---|---|
| `Number` | A decimal number. A value that is no number, or one beyond the range of a decimal, is no value |
| `Boolean` | True or false |
| `Text` | Text; the value of an enumeration is its name |
| `Duration` | A duration |
| `DateTime` | A point in time |

## Paths

Expressions use the syntax of [page expressions](pages.md#live-expressions) without pipes and variables, with arithmetic, `??` for a fallback and `min` and `max`, as in `max(0, Power) + (./Battery ?? 0)`. See also [Conditions](pages.md#conditions) and the [expression reference](https://github.com/RicoSuter/Namotion.Interceptor/blob/master/docs/expressions.md).

| Path | Means |
|---|---|
| Without `/`, such as `Power` in the example | A property of the same subject |
| `./` or with `/` | Relative to the same subject |
| `../` | One level up |
| Starting with `/` | From the root |

- **A bare word after a comparison operator is text**, as in page expressions, so compare with a property of the same subject as `./Limit`. Put spaces around `/` when dividing, as in `Power / Limit`.
- **Some values cannot be read**: a secret, a property excluded from expressions, and a value whose type holds a secret member, such as a record with a secret property. They are no value.
- **Roles do not limit the reads.** Virtual subjects read every value whatever the roles of their viewers, the roles and the display names of users included, but never what the [system rules](authorization.md#system-rules) hide from automations, such as the private details and the account state of users like their email, and agents, and a binding reads the same way. Such a value is missing.
- **A property that appears later**, such as one of a device that loads later or one added at run time, is picked up automatically.

## State and helpers

A property with `state` is state: shown in the UI, recorded in history and exposed over OPC UA and MCP. Without `state` it is a helper: hidden, but other expressions of the subject can read it.

A virtual property makes the values it reads readable, and the targets of its bindings writable, under its own path on every surface that sees it: the UI, history, OPC UA and MCP. With `state` it publishes the value it copies wherever virtual state goes, also when the source is not state, so do not bind or compute values you would not show there.

## Attributes

`attributes` holds registry attributes of a property, such as `Minimum`, `Maximum` or `IsEnabled`. An attribute is defined like a property, with an expression or a binding and a data type, and can have attributes of its own. A constant is an expression such as `"expression": "0"`.

## Errors

An entry that is not valid is left out, and the others apply. The status of the subject is then **Error**, its message names each entry left out and why, and the same list is logged as one warning. An entry is left out when:

- **Its name is not valid.** A name has letters, digits and underscores only and does not start with a digit.
- **The subject type declares its name**, such as `Title`, `Status` or `IconName` of the virtual subject or `Title` of a nested subject. The editor shows this before you save.
- **Another property of its subject has its name when the subject is added**, such as the `Delete` operation that a storage adds to the subjects it holds. The status reports it as taken; the editor does not know such names in advance.
- **It reads through more than 64 other entries of its subject in a row**, such as `A` reading `B`, `B` reading `C` and so on, as a longer chain would overflow the stack when a source changes.

A binding cannot write a configuration property, such as the host of a device, as only the configuration of its subject sets it: the editor does not offer one, and a write is rejected, while reading still works. Use an expression to show a configuration value. A write to a binding is also rejected when:

- the target is missing, has no public setter or holds subjects;
- the subject may not read the target, see [Paths](#paths), or the target belongs to the authorization, a role or a user;
- the value does not convert to the type of the target. A whole-number property rejects a value with a fraction instead of rounding it, and an enumeration takes a name only: a number or a name it does not define is rejected;
- the binding writes itself through other bindings, such as two bindings that point at each other.

## Limitations

- **A change of the properties creates the subject again.** The registry cannot remove a property yet, so a saved change of `properties` replaces the subject with a new instance at the same path. Pages, automations and history follow it by its path.
- **A binding does not take over the attributes of its target.** Its `Minimum`, `Maximum` and `IsEnabled`, title and unit are not copied, so declare the attributes and the state you need. The editor offers to take over the data type and unit once, when you pick the target; see [The editor](#the-editor).
- **No time in expressions.** Expressions have no variables such as `now`, so a value based on the current time would not be calculated again.
- **No values over time.** An expression is calculated from the current values only and keeps nothing between calculations, so it cannot add up a power into an energy. Make the power state, so history records it, and chart its energy per day or month with the `Integral` aggregation of a [HistoryChart](widgets/history-chart.md).
- **A change of the structure recalculates every virtual property that reads a path with `/`**, also one that reads `./Limit`, whenever a subject is added, removed or moved anywhere or a property is added at run time, even when none of its paths leads through the change. A property that reads only bare names, such as `Power`, follows its own subject only. A value that stays the same is not published again, so only the calculation costs time.
- **Entries must not read each other.**
  - **Within one virtual subject**, such as `A` reading `B` and `B` reading `A`, also through absolute paths that start with the path of the subject or relative paths that leave the subject and come back: the editor shows them and disables **Save**. When the subject is added they are left out and reported in the status, which is then **Error**.
  - **Through other virtual or HTTP subjects**, such as `A` of `/First` reading `/Second/B` and `B` of `/Second` reading `/First/A`: the editor shows them with the chain, for example `A: The entry reads itself through /Second/B.`, and disables **Save**, but they are not rejected when the subjects are added; see the next point.
  - **In a new subject**, which has no path before it is created, the editor does not check cycles across subjects yet, and misses entries that read each other through the absolute path of the subject or through `../Name/...` with its name. These are left out when the subject is added.
- **A cycle across virtual or HTTP subjects that is created outside the editor is not reported.** A hand-edited file, or moving or renaming a subject, can close such a cycle. The read that closes it then gets no value, so the properties of the cycle usually have none, and their values appear once the cycle is broken, without a restart.
- **Entries that read other entries cost time on every change.** Entries that read the same entry many times, and long chains of entries that each read the next, are calculated again on every change of a source and can make HomeBlaze slow, so keep chains short and read an entry once per expression. Very large virtual subjects, with thousands of entries, also slow down validation and the editor. The limit on chains in [Errors](#errors) applies within one virtual subject; chains across virtual subjects are not limited.
- **Store virtual and HTTP subjects in a storage.** Such a subject in the root configuration file takes a change of its properties only after a restart.
- **Only virtual and HTTP subjects have virtual properties.** Adding computed properties to an existing subject, such as a device, needs the registry to remove properties first (#964).

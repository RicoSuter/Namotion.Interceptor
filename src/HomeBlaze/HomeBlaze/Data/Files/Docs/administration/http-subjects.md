---
title: HTTP Subjects
navTitle: HTTP Subjects
---

# HTTP Subjects

An HTTP subject reads JSON from one or more URLs and turns it into properties and nested subjects. Use one for a local device or service that answers JSON over HTTP but has no HomeBlaze library, such as a cable modem, a heat pump gateway or a small sensor. The properties can be recorded in history, shown on pages and used by automations like any other state.

It has the entries of a [virtual subject](virtual-subjects.md), expressions, bindings and nested subjects, whose names, data types, state and attributes are described there. This page covers what it adds: **JSON** entries, which take their value from the answer of a URL, and [dictionaries](#dictionaries).

## Quick start

Create a subject of the type **HTTP subject**. A new subject is set up in the create dialog and finished with **Create**; an existing one opens in the same editor with the pencil on the subject panel in the Browser and is finished with **Save**.

1. On the **Sources** tab, add a source with **Source** below the list, with a name such as `downstream` and the URL of the device.
2. Select **Fetch** below the URL to read it once and see the answer.
3. On the **Properties** tab, select the subject at the top of the tree and add a property. Choose **JSON**, pick the source, enter a [query](#queries) such as `$.downstream.channels[*]`, and choose the aggregate `Count` and the data type. The line below shows the value.
4. Select **Create**, or **Save** for an existing subject.

The values show as soon as the first answer has arrived. Until then the status is **Starting**.

## The editor

The editor is the one of [virtual subjects](virtual-subjects.md#the-editor), with these additions:

- **Sources tab.** The list of the sources, and the name, interval and URL of the selected one. A source with a problem is marked in the list, and the problem shows under its field, such as the URL. The raw answer that **Fetch** reads shows only here.
- **The value line** below the data type of a JSON entry shows the value that the query gives for the fetched answer. Before the source has been fetched it shows **Fetch** in place of the value, and after a fetch a button to fetch again. A fetch on either tab serves both, and a failed fetch shows its error on that line.
- **Dictionaries.** **Dictionary** adds a dictionary to the selected subject, and **Property** with the dictionary or one of its entries selected adds an item entry. After a fetch, the line below the fields of the dictionary shows how many items it finds, the keys of the first ten in the order of the answer and how many it skips, and each item entry shows its value for the first item with a usable key.

## The configuration

An HTTP subject is stored as a JSON file, such as `Files/Modem.json` in the [data folder](configuration.md#data-folder). Its `sources` name the URLs, and each JSON entry in `properties` refers to a source by name:

```json
{
  "$type": "HomeBlaze.Virtual.HttpSubject",
  "title": "Cable modem",
  "sources": {
    "downstream": { "url": "http://192.168.100.1/rest/v1/cablemodem/downstream", "interval": "00:01:00" }
  },
  "properties": {
    "ChannelCount": {
      "json": "$.downstream.channels[*]",
      "source": "downstream",
      "aggregate": "Count",
      "dataType": "Number",
      "state": { "title": "Downstream channels" }
    },
    "LockedCount": {
      "json": "$.downstream.channels[?@.lockStatus == true]",
      "source": "downstream",
      "aggregate": "Count",
      "dataType": "Number",
      "state": { "title": "Locked channels" }
    },
    "HighestPower": {
      "json": "$.downstream.channels[*].power",
      "source": "downstream",
      "aggregate": "Maximum",
      "dataType": "Number",
      "state": { "title": "Highest power" }
    },
    "AllLocked": {
      "expression": "./ChannelCount > 0 && ./LockedCount == ./ChannelCount",
      "dataType": "Boolean",
      "state": { "title": "All locked" }
    }
  }
}
```

| Setting | Meaning |
|---|---|
| `sources` | The URLs, by name. A name follows the rules of entry names: letters, digits and underscores, not starting with a digit |
| `url` | An absolute `http` or `https` URL without a user name or password |
| `interval` | The time between two reads, counted from the end of a read. From 1 second to 30 days. Left out, it is 1 minute |
| `json` | A [query](#queries) on the answer of the source |
| `source` | The name of the source that the query reads. Required with `json`, also with only one source, and not allowed on other entries or on the [items of a dictionary](#dictionaries) |
| `aggregate` | Optional. Combines the values that the query selects; see [Aggregate](#aggregate) |
| `dataType` | Required. See [Values](#values) |

- A JSON entry can be a property or a nested property of a nested subject, but not an attribute. A virtual subject cannot have JSON entries, and the editor and the status say so.
- A change of `sources` or `properties` creates the subject again, so its values are empty until the next answer.
- A source without entries is read too, so that its status shows.

## Queries

A query is written in JSONPath, a subset of [RFC 9535](https://www.rfc-editor.org/rfc/rfc9535). It runs on the whole answer of its source, and `$` is the root of that answer. These recipes assume an answer such as `{ "channels": [ { "channelId": 3, "power": 41.5, "lockStatus": true } ], "eventlog": [ { "message": "No Ranging Response received - T3 time-out" } ] }`:

| You want | Query | Aggregate |
|---|---|---|
| A field | `$.channels[0].power` | |
| The number of items | `$.channels[*]` | `Count` |
| The number of items that match | `$.channels[?@.lockStatus == true]` | `Count` |
| The highest value | `$.channels[*].power` | `Maximum` |
| The sum | `$.channels[*].power` | `Sum` |
| One item by its key | `$.channels[?@.channelId == 3].power` | `First` |
| Events with a text | `$.eventlog[?search(@.message, 'T3 time-out')]` | `Count` |

### What the subset supports

- The root `$`, required at the start.
- A member by name: `.name` (letters, digits and `_`, not starting with a digit), or `['name']` with single or double quotes for other keys, such as `['switch:0']`.
- An index such as `[0]`, which is zero or positive.
- The wildcard `[*]` or `.*`: all items of an array or all values of an object.
- A filter `[?...]`: one term, or several joined with `&&`. A term is a `search()` call or a comparison (`==`, `!=`, `<`, `<=`, `>`, `>=`) between an `@` path and a text, a number, `true`, `false` or `null`. An `@` path starts at the item and uses names and indexes only.
- `search(@.field, 'pattern')`: true when the field is text that contains a match of the pattern. The pattern is a text in quotes. Keep it to plain characters, `.`, character classes, `*`, `+`, `?` and alternation with `|`.

Everything else is rejected when the configuration is checked, with a message naming the position in the query, such as `..`, slices, unions, negative indexes, other functions such as `length()` or `match()`, `$` inside a filter, `||`, `!`, parentheses, comparing two `@` paths and a filter that only tests whether a field exists.

As in the RFC, values of different types are not equal, so `"3"` does not equal `3`, and `@.name != null` is also true when an item has no `name`. JSONPath has no arithmetic: to scale or combine values, add an expression entry that reads the JSON entry, such as `./HighestPower * 1000`.

### Aggregate

Without `aggregate`, a query has to select at most one value. No value gives no value, and several are an error of the entry: `The query finds 3 values; set aggregate to combine them.` With `aggregate`, JSON `null` values are skipped:

| `aggregate` | Result |
|---|---|
| `Count` | The number of values; 0 when there are none. Needs the data type `Number` |
| `Sum` | The sum of the numbers; 0 when there are none |
| `Minimum`, `Maximum` | The smallest or largest number; no value when there are none |
| `First` | The first value in the order of the answer; no value when there is none |

`Sum`, `Minimum` and `Maximum` accept numbers only; other values, also text that holds a number, are an error of the entry. As their result is a number, they cannot have the data type `DateTime`, which is reported when the configuration is checked. `aggregate` needs a query with a wildcard or a filter.

**A missing array is not an empty one.** When the value that the first wildcard or filter applies to is missing, `null` or neither an array nor an object, the entry has no value, so a device that stops sending a list does not record 0. An empty array gives a `Count` and `Sum` of 0. Items that lack the queried field are skipped, so `$.channels[*].power` with `Sum` gives 0 when no item has a `power`. This differs from RFC 9535, which does not tell a missing array from an empty one.

## Dictionaries

A dictionary turns the items of a JSON array into one nested subject each, keyed by a value of the item, such as one subject per channel of a cable modem. Every item gets the same entries, configured once under `items`:

```json
{
  "properties": {
    "Downstream": {
      "properties": {
        "Channels": {
          "json": "$.downstream.channels[*]",
          "source": "downstream",
          "key": "$.channelId",
          "items": {
            "FrequencyHz": { "json": "$.frequency", "dataType": "Number" },
            "Frequency": { "expression": "./FrequencyHz / 1000000", "dataType": "Number", "state": { "title": "Frequency", "unit": "Megahertz" } },
            "Snr": { "json": "$.snr", "dataType": "Number", "state": { "title": "SNR (dB)" } }
          }
        }
      }
    }
  }
}
```

| Setting | Meaning |
|---|---|
| `json` | A [query](#queries) that selects the items, with a wildcard such as `[*]` or a filter. A filter such as `$.downstream.channels[?@.channelType == 'ofdm']` selects only some of them |
| `source` | The name of the source that the query reads |
| `key` | A query on an item that selects one text or number, such as `$.channelId`, where `$` is the item. A number becomes its invariant text, `1` and not `1.0` |
| `items` | The entries of every item, at least one: JSON entries without `source`, whose query reads the item, and expressions, where `./` is the subject of the item and `../` the subject that holds the dictionary |

The values of an item have paths such as `Downstream/Channels[1]/Snr`, which always means the item with the key 1, so its history stays with it. When a dictionary is configured wrong, the status says why. See [the editor](#the-editor) to add one.

- **Each answer sets the items.** A new key adds a subject, a missing key removes it, and the others stay with their history.
- **The items are ordered by key**, whatever order the answer has: keys that are numbers by their value (1, 2, 10), then the other keys ordinally.
- **An item is skipped** when its key is missing, is not text or a number, is a number too large to be exact, or has other characters than letters, digits, `_`, `-`, `.` and `:` (or is empty, `.` or `..`), when an earlier item has the same key, and after 500 items with a usable key. The status counts them, such as `Downstream/Channels: 2 items without a usable key`.
- **A missing array is not an empty one.** A failed read keeps the items and empties their values. So does an answer in which the first wildcard or filter of the query finds no array or object, and the status says why: `Downstream/Channels: The query finds no array.` So does a query that selects more than 10,000 items, the [limit](#limits) of a query, before any item is skipped. An empty array removes all items.
- **An error of an item entry is shown once** for all items, such as `Downstream/Channels[*]/Snr: The text is not a number. ... (2 items)`.
- **Dictionaries are allowed in HTTP subjects only**, also in their nested subjects. A dictionary has no `aggregate`, data type, state or attributes, but an item entry can have an `aggregate`. The `items` have no bindings, nested subjects or dictionaries.
- **A dictionary is read-only** like a JSON entry: only the answers of its source set its items.

## Values

A JSON value is converted to the data type of the entry:

| Data type | Accepted JSON |
|---|---|
| `Number` | A number, or text that holds one: invariant culture, an optional sign, decimals and an exponent, without thousands separators or units |
| `Boolean` | `true`, `false`, and the numbers 0 and 1 |
| `Text` | Text, a number or a boolean, which is shown as `true` or `false` |
| `Duration` | A number of seconds, or text in ISO 8601 in days, hours, minutes and seconds such as `PT1H30M`, `P1DT2H` or `PT0.5S`, or text in the form `d.hh:mm:ss` such as `1.05:07:29`, `00:00:30` or `00:00:00.5`. A leading `-` makes the duration negative, such as `-PT30S` or `-00:01:00`. Only seconds can have a fraction, with a dot and 1 to 7 digits. Rejected: years and months, which have no fixed length, weeks (use days, such as `P7D`), a fraction of another unit such as `PT0.5H`, spaces around the text, and text that holds only a number such as `"30"`, which could mean seconds or days (read it as `Number`) |
| `DateTime` | Text in ISO 8601 with `Z` or an offset with a colon, such as `2026-12-20T14:00:00Z`; an offset such as `+0100` and epoch numbers are rejected, so read those as `Text` or `Number` |

JSON `null` and a field that is not there are no value. A value is also no value when it does not fit, such as a number out of range, an array, an object or text that is not a number. Then the status message names the entry and says why.

## Status

The status describes the reads of all sources.

| Situation | Status | Connected | Message |
|---|---|---|---|
| The subject is not attached | Stopped | No | |
| No source is configured | Stopped | No | No source configured |
| A source has not been read yet | Starting | No | |
| All sources answered | Running | Yes | |
| Some sources failed | Running | No | Each failed source with its reason, such as `Source modem: The server answered 500.` |
| All sources failed | Error | No | Each source with its reason |
| A source or an entry is not valid | Error | By the last reads | What is wrong, such as an unknown source name |
| A result does not fit its data type or cannot be aggregated | Unchanged | Unchanged | The path of the entry and why |
| A dictionary finds no array, skips items or an item entry fails | Unchanged | Unchanged | The path of the dictionary or of the item entry and why |

The icon is red for an error, yellow when only some sources fail, and neutral otherwise, also while the subject starts. `LastUpdated` is the time of the last successful read of any source.

## When a read fails

A read fails when there is no answer, the server does not answer with a success status, the answer is no JSON, or it breaks a [limit](#limits). Then:

- **The entries of that source have no value.** History shows a gap. The other sources are not affected and keep updating.
- **An expression over such a value has no value too.** An expression with a fallback such as `(X ?? 0)` becomes 0, and that 0 is recorded. Leave the fallback out when a gap is the better answer.
- **The next try comes sooner.** After a failure HomeBlaze tries again after the interval or after 30 seconds, whichever is shorter.
- **The log gets one warning** at the first failure, and one information line when the source answers again, not one for each read.

## Limits

| Limit | Value |
|---|---|
| Time for a read | 10 seconds |
| Size of an answer | 1 MB, after decompression |
| Compressed answers | Accepted (gzip, deflate and Brotli) |
| Values a query selects | 10,000; more fails the query, not the read, with `The query selects more than 10000 values, the limit of a query.` |
| Redirects | Not followed. The message says only whether the target is on the same host, such as `The server answered 301, a redirect to https on the same host, which is not followed.`, and never names the target |
| Answer shown in the editor | The first 100 KB |

## Security

Only a full administrator creates an HTTP subject, changes its sources and entries and uses its editor, see [Administration](authorization.md#administration). HomeBlaze itself then reads the configured URLs at each interval, whoever is signed in. It reads no other URLs, but:

- **The Fetch button reads any address that the server can reach**, and shows the answer in the editor, so only to a full administrator. Do not make someone an administrator who should not see what the server sees on your network. The values that the entries select from the answer are read like every other value, by everyone whose roles allow it.
- **A URL, and a token in it, is stored and shown as plain text** in the configuration file, in the editor and wherever the configuration of the subject is shown. A URL is ordinary configuration and no secret, so everyone whose roles may read the subject can read it, agents and `/mcp` clients included; the built-in role `reader` allows that, see [Built-in Roles](authorization.md#built-in-roles). Use a URL with a token only when all of them may see the token.
- **Expressions, also those of the items of a dictionary, and bindings** read and write with the limits of a virtual subject, whatever the roles of the viewers of the subject, see [Paths](virtual-subjects.md#paths) and [Errors](virtual-subjects.md#errors).
- **URLs never appear in messages and logs.** They name the source instead, so that a token in a URL does not leak through the status or the log.
- **A source can read any address that the server can reach**, also `localhost`, the internal network and cloud metadata endpoints such as `169.254.169.254`, which browsers on your network may not reach. A full administrator can read JSON from them, and so can whoever can change the configuration files on the server, so give both only to people you trust.

## Limitations

- **Arrays without a key, mapped by position, are not supported yet.** A [dictionary](#dictionaries) needs a key in each item. Add an entry for each item you need, such as `$.channels[0].power`.
- **No headers, no login, no POST.** An HTTP subject sends a plain GET request, without cookies and without a proxy. A device that needs a login or a header is not supported yet.
- **No self-signed HTTPS.** A certificate that the system does not trust fails the read with `The connection failed, as it could not be secured.` Use `http` on a trusted network instead.
- **Only JSON.** Other formats such as XML or HTML are not parsed.
- **Read only.** An HTTP subject does not write to the device.
- **No current time in queries or URLs.** An answer that lists the whole day, such as prices in 15-minute slots from midnight, cannot be narrowed to the current slot. Only an API that starts its list at the current time gives a current value with `[0]`.
- **Parallel arrays cannot be joined.** An answer with one array of times and one of values gives no pairs; only an aggregate over one of the arrays works.
- **Health endpoints do not fit.** A plain-text answer, such as `Healthy` from an ASP.NET Core `/health` endpoint, fails the read as not JSON, and an unhealthy `503` fails the read instead of giving a value.
- **Numbers are decimals.** Numbers are compared and converted as decimals with about 28 significant digits, so values in an answer beyond that are rounded, for example 1e-400 becomes 0. A query with such a number fails validation.
- **The [limitations of virtual subjects](virtual-subjects.md#limitations) apply too.**

## Follow-ups

- Each read buffers the answer twice (the response buffer and the parsed document); answers over 85 KB at short intervals create large object heap garbage.
- Each poll of a dictionary allocates two dictionaries per answer, a key string per item and a closure when a source has no dictionaries; small at the item limit and polling intervals.
- Marking problems in the editor's tree builds each row's path and a closure on every render, so the work grows with the rows times the problems on each keystroke.
- Selecting a problem of a duplicate name in the problems menu opens the first entry with that name.
- The limits of a read (1 MB answer, 10,000 values per query, 500 items per dictionary) are fixed; make them configurable when a device needs more.
- Secret placeholders in URLs: a URL such as `http://meter/status?token={MeterToken}` would keep only the token in the secret store, so that the rest of the URL stays readable. Until then a token is readable with the configuration, see [Security](#security).

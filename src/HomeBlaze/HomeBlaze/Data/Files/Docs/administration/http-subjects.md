---
title: HTTP Subjects
navTitle: HTTP Subjects
---

# HTTP Subjects

An HTTP subject reads JSON from one or more URLs and turns it into properties and nested subjects. Use one for a local device or service that answers JSON over HTTP but has no HomeBlaze library, such as a cable modem, a heat pump gateway or a small sensor. The properties can be recorded in history, shown on pages and used by automations like any other state.

An HTTP subject has the same entries as a [virtual subject](virtual-subjects.md): expressions, bindings, integrals and nested subjects. It adds one more kind, a **JSON** entry, which takes its value from the answer of a URL. The entry kinds, names, state and attributes are described on [Virtual Subjects](virtual-subjects.md), so this page covers only what is new.

## Quick start

Create a subject of the type **HTTP subject** and open its editor, the pencil on the subject panel in the Browser.

1. Under **Sources**, add a source. Give it a name such as `upstream` and the URL of the device.
2. Select **Fetch**. The editor reads the URL once and shows the answer.
3. Select the subject at the top of the tree and add a property. Choose **JSON**, pick the source, enter a query such as `length(channels)` and choose the data type. The editor shows the value that the query gives for the fetched answer.
4. Select **Save**.

The values show as soon as the first answer has arrived. Until then the status is **Starting**.

## The configuration

An HTTP subject is stored as a JSON file. Its `sources` name the URLs, and each JSON entry in `properties` refers to a source by name:

```json
{
  "$type": "HomeBlaze.Virtual.HttpSubject",
  "title": "Cable modem",
  "sources": {
    "upstream": { "url": "http://192.168.100.1/rest/v1/cablemodem/upstream", "interval": "00:01:00" }
  },
  "properties": {
    "Channels": {
      "json": "length(upstream.channels)",
      "source": "upstream",
      "dataType": "Number",
      "state": { "title": "Upstream channels" }
    },
    "LockedChannels": {
      "json": "length(upstream.channels[?lockStatus])",
      "source": "upstream",
      "dataType": "Number",
      "state": { "title": "Locked channels" }
    },
    "HighestPower": {
      "json": "max(upstream.channels[*].power)",
      "source": "upstream",
      "dataType": "Number",
      "state": { "title": "Highest power" }
    },
    "AllLocked": {
      "json": "(length(upstream.channels) > `0` || null) && length(upstream.channels[?lockStatus]) == length(upstream.channels)",
      "source": "upstream",
      "dataType": "Boolean",
      "state": { "title": "All locked" }
    }
  }
}
```

`AllLocked` has no value without channels, as `0 == 0` would be true. `LockedChannels` and `HighestPower` handle a channel that lacks the field as described in [Missing fields](#missing-fields).

| Setting | Meaning |
|---|---|
| `sources` | The URLs, by name. A name follows the rules of entry names: letters, digits and underscores, not starting with a digit |
| `url` | An absolute `http` or `https` URL without a user name or password |
| `interval` | The time between two reads, counted from the end of a read. From 1 second to 30 days. Left out, it is 1 minute |
| `json` | A [JMESPath](https://jmespath.org) query on the answer of the source. The answer is the root, so `upstream.channels` means the field `upstream` of the answer, as in the example |
| `source` | The name of the source that the query reads. Required with `json`, also with only one source, and not allowed on other entries |
| `dataType` | Required. See [Values](#values) |

A JSON entry can be a property or a nested property of a nested subject, but not an attribute. A virtual subject cannot have JSON entries, and the editor and the status say so. A change of `sources` or `properties` creates the subject again, so its values are empty until the next answer. A source without entries is read too, so that its status shows.

## Queries

A query is evaluated on the whole answer of its source, and the result has to be one value of the data type. These recipes assume an answer such as `{ "channels": [ { "channelId": 3, "power": 41.5, "lockStatus": true }, ... ] }`:

| You want | Query | When an item lacks the field |
|---|---|---|
| A field | `channels[0].power` | No value |
| The number of items | `length(channels)` | Not affected |
| The number of items that match | `length(channels[?lockStatus])` | The item does not match, so all items without it give 0 |
| The highest value | `max(channels[*].power)` | The item is skipped; no value when no item has it |
| The sum | `sum(channels[*].power)` | The item is skipped; 0 when no item has it |
| One item by its key | ``channels[?channelId == `3`] | [0].power`` | No value |

A filter such as `[?channelId == ...]` always returns a list, also when one item matches, and a list is not a value. Append ` | [0]` to take the first match, as in the last row. Numbers in a comparison are written in backticks. See [jmespath.org](https://jmespath.org) for the whole language.

JMESPath has no arithmetic. To scale or combine values, add an expression entry that reads the JSON entry, such as `./HighestPower * 1000`.

### Missing fields

A filter, an aggregate and a comparison turn a field that the device leaves out into a value instead of no value, as the recipes above show, and `` missing == `1` `` is `false`. That 0 or "off" is recorded in history like a real value. Query the field itself, as in `channels[0].lockStatus`, or check first that every item has the field, when a missing field should show as no value:

| Instead of | Query that gives no value when the field is missing |
|---|---|
| `length(channels[?lockStatus])` | `` length(channels[*].lockStatus) == length(channels) && length(channels[?lockStatus]) || `null` `` |
| `sum(channels[*].power)` | `` length(channels[*].power) == length(channels) && sum(channels[*].power) || `null` `` |
| `` mode == `3` `` | `` mode && mode == `3` `` |

The first two compare the number of items that have the field with the number of items and give `null`, no value, when they differ. The last one gives no value when `mode` is missing or null, as `&&` stops there.

## Lists

A list turns a JSON array into one nested subject per item, keyed by a field of the item, such as one subject per channel of a cable modem. Every item gets the same entries, configured once under `items`:

```json
"Downstream": {
  "properties": {
    "Channels": {
      "json": "downstream.channels",
      "source": "downstream",
      "key": "channelId",
      "items": {
        "FrequencyHz": { "json": "frequency", "dataType": "Number" },
        "Frequency": { "expression": "./FrequencyHz / 1000000", "dataType": "Number", "state": { "title": "Frequency", "unit": "Megahertz" } },
        "Snr": { "json": "snr", "dataType": "Number", "state": { "title": "SNR (dB)" } }
      }
    }
  }
}
```

| Setting | Meaning |
|---|---|
| `json` | A query on the answer of the source that returns a list |
| `source` | The name of the source, as for a JSON entry |
| `key` | A query on an item that gives its key, usually a field name. The result must be text or a number; a number becomes its invariant text, `1` and not `1.0` |
| `items` | The entries of every item: JSON entries without `source`, whose query reads the item, and expressions, where `./` is the subject of the item and `../` the subject that holds the list |

The values of an item have paths such as `Downstream/Channels[1]/Snr`, which always means the item with the key 1, so its history stays with it.

- **Each answer sets the items.** A new key adds a subject, a missing key removes it, and the others stay with their history. An empty list removes all of them.
- **The items are ordered by key**, whatever order the answer has: keys that are numbers by their value (1, 2, 10), then the other keys ordinally.
- **An item is skipped** when its key is missing, is not text or a number, is a number too large to be exact, or has other characters than letters, digits, `_`, `-`, `.` and `:` (or is `.` or `..`), when an earlier item has the same key, and after the first 500 items. The status counts them, such as `Downstream/Channels: 2 items without a usable key`.
- **A failed read keeps the items** and empties their values, as for other entries. So does an answer whose query gives no list, and the status says why, such as `Downstream/Channels: The query finds no list.`
- **An error of an item entry is shown once** for all items, such as `Downstream/Channels[*]/Snr: The text is not a number. ... (2 items)`.

A list is allowed in an HTTP subject only, also in its nested subjects. It needs a `key`, and its `items` have no bindings, integrals, nested subjects or lists.

In the editor, **List** adds a list to the selected subject, and **Property** with the list selected adds an item entry. After **Fetch**, the list shows how many items it finds with their keys and how many it skips, and each item entry shows its value for the first item with a usable key.

## Values

A JSON value is converted to the data type of the entry:

| Data type | Accepted JSON |
|---|---|
| `Number` | A number, or text that holds one: invariant culture, an optional sign, decimals and an exponent, without thousands separators or units |
| `Boolean` | `true`, `false`, and the numbers 0 and 1 |
| `Text` | Text, a number or a boolean, which is shown as `true` or `false` |
| `Duration` | A number, in seconds |
| `DateTime` | Text in ISO 8601 with `Z` or an offset, such as `2026-12-20T14:00:00Z` |

JSON `null` and a field that is not there are no value, and so are most functions applied to the wrong type of value, such as `length` of a number or `sum` of text. Some functions, such as `abs` of text or of a missing field, make the query fail instead: the entry has no value, and the status message says `The query could not be applied to the answer.` A value is also no value when it does not fit, such as a number out of range, a list, an object or text that is not a number. Then the status message names the entry and says why.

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
| A result does not fit its data type | Unchanged | Unchanged | The path of the entry and why |
| A list finds no list or skips items | Unchanged | Unchanged | The path of the list and why |

The icon is red for an error, yellow when only some sources fail, and neutral otherwise, also while the subject starts. `LastUpdated` is the time of the last successful read of any source.

## When a read fails

A read fails when there is no answer, the server does not answer with a success status, the answer is no JSON, or it breaks a [limit](#limits). Then:

- **The entries of that source have no value.** History shows a gap. The other sources are not affected and keep updating.
- **An expression over such a value has no value too.** An expression with a fallback such as `(X ?? 0)` becomes 0, and that 0 is recorded. Leave the fallback out when a gap is the better answer.
- **An integral that reads it pauses.** It counts the old value until the failure is noticed, and nothing after that. See [Integrals](virtual-subjects.md#integrals).
- **The next try comes sooner.** After a failure HomeBlaze tries again after the interval or after 30 seconds, whichever is shorter.
- **The log gets one warning** at the first failure, and one information line when the source answers again, not one for each read.

## Limits

| Limit | Value |
|---|---|
| Time for a read | 10 seconds |
| Size of an answer | 1 MB, after decompression |
| Compressed answers | Accepted (gzip, deflate and Brotli) |
| Redirects | Not followed. The message names the target without its query |
| Protocols | `http` and `https` only |
| Interval | 1 second to 30 days |
| Answer shown in the editor | The first 100 KB |

## Security

HomeBlaze has no login and belongs on a trusted network. An HTTP subject reads only the URLs that you configure, but keep these points in mind:

- **The fetch button reads any address that the server can reach**, and shows the answer to whoever can edit the subject. Do not give the right to edit subjects to someone who should not see what the server sees on your network.
- **A URL, and a token in it, is stored and shown as plain text**: in the configuration file, in the property panel of the subject and in its editor, so anyone who can read the configuration sees it. Use a URL with a token only when everyone who can read the configuration may see the token.
- **URLs never appear in messages and logs.** They name the source instead, so that a token in a URL does not leak through the status or the log.

## Limitations

- **Lists need a key.** A [list](#lists) whose items have no field to key them by, keyed by position instead, is not supported. Add an entry for each item you need, such as `channels[0].power`.
- **No headers, no login, no POST.** An HTTP subject sends a plain GET request, without cookies and without a proxy. A device that needs a login or a header is not supported yet.
- **No self-signed HTTPS.** A certificate that the system does not trust fails the read with `The connection failed, as it could not be secured.` Use `http` on a trusted network instead.
- **Only JSON.** Other formats such as XML or HTML are not parsed.
- **Read only.** An HTTP subject does not write to the device.
- **The [limitations of virtual subjects](virtual-subjects.md#limitations) apply too.**

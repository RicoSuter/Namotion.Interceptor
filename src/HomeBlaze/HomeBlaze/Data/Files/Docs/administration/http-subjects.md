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
      "expression": "./LockedChannels == ./Channels",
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
| `json` | A [JMESPath](https://jmespath.org) query on the answer of the source. The answer is the root, so `upstream.channels` means the field `upstream` of the answer, as in the example |
| `source` | The name of the source that the query reads. Required with `json`, also with only one source, and not allowed on other entries |
| `dataType` | Required. See [Values](#values) |

A JSON entry can be a property or a nested property of a nested subject, but not an attribute. A virtual subject cannot have JSON entries, and the editor and the status say so. A change of `sources` or `properties` creates the subject again, so its values are empty until the next answer. A source without entries is read too, so that its status shows.

## Queries

A query is evaluated on the whole answer of its source, and the result has to be one value of the data type. These recipes assume an answer such as `{ "channels": [ { "channelId": 3, "power": 41.5, "lockStatus": true }, ... ] }`:

| You want | Query |
|---|---|
| A field | `channels[0].power` |
| The number of items | `length(channels)` |
| The number of items that match | `length(channels[?lockStatus])` |
| The highest value | `max(channels[*].power)` |
| The sum | `sum(channels[*].power)` |
| One item by its key | ``channels[?channelId == `3`] | [0].power`` |

A filter such as `[?channelId == ...]` always returns a list, also when one item matches, and a list is not a value. Append ` | [0]` to take the first match, as in the last row. Numbers in a comparison are written in backticks. See [jmespath.org](https://jmespath.org) for the whole language.

JMESPath has no arithmetic. To scale or combine values, add an expression entry that reads the JSON entry, such as `./HighestPower * 1000`.

A comparison inside a query gives `false` for a field that is missing, not no value. `` missing == `1` `` is `false`, so a query that compares turns a field that the device leaves out into "off". Query the field itself, as in `lockStatus`, when you want a missing field to show as no value.

## Values

A JSON value is converted to the data type of the entry:

| Data type | Accepted JSON |
|---|---|
| `Number` | A number, or text that holds one: invariant culture, an optional sign, decimals and an exponent, without thousands separators or units |
| `Boolean` | `true`, `false`, and the numbers 0 and 1 |
| `Text` | Text, a number or a boolean, which is shown as `true` or `false` |
| `Duration` | A number, in seconds |
| `DateTime` | Text in ISO 8601 with `Z` or an offset, such as `2026-12-20T14:00:00Z` |

JSON `null` and a field that is not there are no value, and so is a function applied to the wrong type of value, such as `length` of a number. A value is also no value when it does not fit, such as a number out of range, a list, an object or text that is not a number. Then the status message names the entry and says why. A list gets a hint to append ` | [0]`.

## Status

The status describes the reads of all sources.

| Situation | Status | Connected | Message |
|---|---|---|---|
| The subject is not attached | Stopped | No | |
| No source is configured | Stopped | No | No source configured |
| A source has not been read yet | Starting | No | |
| All sources answered | Running | Yes | |
| Some sources failed | Running | No | Each failed source with its reason |
| All sources failed | Error | No | Each source with its reason |
| A source or an entry is not valid | Error | By the last reads | What is wrong, such as an unknown source name |
| A result does not fit its data type | Unchanged | Unchanged | The path of the entry and why |

The message names a source and never shows its URL. The icon is red for an error, yellow when only some sources fail, and neutral otherwise, also while the subject starts. `LastUpdated` is the time of the last successful read of any source.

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
| Logins | None: no user name in the URL, no headers, no cookies, no proxy |
| Interval | 1 second to 30 days |
| Answer shown in the editor | The first 100 KB |

## Security

HomeBlaze has no login and belongs on a trusted network. An HTTP subject reads only the URLs that you configure, but keep these points in mind:

- **The fetch button reads any address that the server can reach**, and shows the answer to whoever can edit the subject. Do not give the right to edit subjects to someone who should not see what the server sees on your network.
- **A token in a URL is stored as plain text** in the configuration file. Use it only for a token that may be stored there.
- **URLs never appear in messages and logs.** They name the source instead, so that a token in a URL does not leak through the status or the log.

## Limitations

- **No list items as subjects.** A list in the answer cannot become one nested subject per item. Add an entry for each item you need, such as `channels[0].power`, or query an item by its key.
- **No headers, no login, no POST.** An HTTP subject sends a plain GET request. A device that needs a login or a header is not supported yet.
- **No self-signed HTTPS.** A certificate that the system does not trust fails the read with `The connection failed, as it could not be secured.` Use `http` on a trusted network instead.
- **Only JSON.** Other formats such as XML or HTML are not parsed.
- **Read only.** An HTTP subject does not write to the device.
- **No attributes from JSON.** A JSON entry is a property. An attribute can be an expression or a binding.

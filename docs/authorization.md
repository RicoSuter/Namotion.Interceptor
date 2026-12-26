# Authorization

The `Namotion.Interceptor.Authorization` library decides role-based permissions over a subject graph: which properties a principal may read and write, which methods it may execute, and anything else an application defines as an action. Roles are data, compiled into an `AuthorizationPolicy` per principal. The library knows the graph through `Namotion.Interceptor.Registry` and nothing about any application: tags, actions beyond `read` and `write`, and where the roles come from are the application's. The reasoning behind the design is in [Authorization design](design/authorization.md).

## Model

A **rule** has three selectors and a list of actions. It applies to an action on a member when the action is listed and every selector that is not empty matches, so a rule without selectors applies to every member, except that an allow rule covers a member with an [opt-in tag](#opt-in-tags) only when it names every opt-in tag of the member:

| Property | Matches when |
|---|---|
| `Paths` | a pattern matches the member's path exactly or, for a location-independent pattern such as `**.TurnOn`, the member's segment, see [Path patterns](#path-patterns); a member of a subject reachable by several paths matches if any of them does, see [Subjects with several paths](#subjects-with-several-paths) |
| `Types` | the subject is assignable to a type or interface with that full name, as `Type.FullName` spells it and compared case-sensitively, such as `MyApp.Devices.ILight`, or `MyApp.Outer+Nested` for a nested type; a full type name is the namespace and the type name, C# identifiers separated by `.`, with `+` before each nested type and no `.` after it, and has no generic arguments, assembly or wildcards; any other value fails compilation. A type in the global namespace cannot be selected; use paths or tags |
| `Tags` | the member carries every listed tag, as the application's `IMemberTagProvider` reports them |
| `Actions` | the action asked about is listed; a rule lists at least one, and a rule naming an action that is not known fails compilation |

An **action** is a name. `PermissionAction.Read` and `PermissionAction.Write` are built in; an application defines others, such as `execute` or `history`, and passes every action a rule may name as the known actions of `AuthorizationDefinition.Create`. At most 64 actions are supported, `read` and `write` included.

The tag provider declares every tag a rule may name, in two lists that `AuthorizationDefinition.Create` reads once, compared ignoring case:

- `IMemberTagProvider.OptOutTags`: tags an allow rule covers without naming them, such as `state` or `configuration`.
- `IMemberTagProvider.OptInTags`: tags only an allow rule naming them covers, see [Opt-in tags](#opt-in-tags).

```csharp
public sealed class MyTagProvider : IMemberTagProvider
{
    public ImmutableArray<string> OptOutTags { get; } = ["state"];

    public ImmutableArray<string> OptInTags { get; } = ["secret", "unfiltered"];

    public ImmutableArray<string> GetTags(RegisteredSubjectProperty member) => ...; // a shared array per combination of tags
}
```

A rule naming a tag in neither list fails its role, as an unknown action does, so a misspelled tag cannot silently match nothing. A tag in both lists fails `Create`. A member may carry tags in neither list; no rule can select them.

A **member** is any registered property of a subject: a property, a method an application registers as a property, or an attribute, which is evaluated on its own with its own tags.

A **role** has a name, the names of roles it includes, `Allow` rules and `Deny` rules. Its effective rules are its own and those of every included role, transitively; includes may form a diamond, whose shared role counts once.

Action names and tags compare ignoring case. Role names, type names and path patterns compare exactly.

`PermissionRule` and `AuthorizationRole` are records whose equality compares their arrays element by element and in order, actions and tags ignoring case, role names and includes ordinally, the other selector values exactly. Order counts because it decides which rule `Explain` reports.

## How allow and deny combine

For one principal, conceptually over the whole graph:

1. Start empty: nothing is allowed.
2. Add everything every allow rule of the principal's roles matches. Order does not matter; it is a union. A member with an opt-in tag is added only by an allow rule that names every opt-in tag of the member, see [Opt-in tags](#opt-in-tags).
3. Remove everything any deny rule of those roles, or any system deny rule of the application, matches. A deny removes what it matches whatever role allowed it.

What is left is allowed. `IsAllowed` computes `any allow matches && no deny matches` per question, which gives the same answer without materializing the set. Consequences:

- A role cannot undo a deny of a role it includes; carve-outs belong in the including role, reusable roles should mostly allow.
- Naming several roles for a principal is the same as one role that includes them all.
- No matching allow means denied.

A **subject** is readable (`IsReadable(RegisteredSubject)`) when at least one of its members is readable and it is reachable: some chain of parents leads from it to the configured root supplied by the application (see [Subjects with several paths](#subjects-with-several-paths)) on which every subject-holding property is readable. A deny with `read` on a subject-holding property, such as `Home.Cameras`, therefore makes the subjects it holds and every branch beneath them unreachable through that property, so they are not readable as subjects and browsing leaves them out, while `CanRead(member)` still allows their members, as it answers for the member alone. A caller that reads, writes or invokes a member directly therefore also asks `IsReadable` of its subject. A subject that another readable property also holds stays reachable through that property. `Home.Cameras.**` denies the members as well, which hides the branch wherever it is reached. The link is the property itself: a pattern naming one entry of a collection or dictionary, such as `Home.Rooms[Kitchen]`, names no member and fails compilation (see [Path patterns](#path-patterns)), so excluding one entry takes `Home.Rooms[Kitchen].**`, which denies the entry's members and makes the entry and every subject beneath it not readable.

## Opt-in tags

Some members must stay closed to roles that allow broadly, such as secrets, an operation that returns entries no role filters, or members whose use is a capability of its own. The tag provider's `OptInTags` mark them: an allow rule covers a member carrying an opt-in tag only when its `Tags` selector names every opt-in tag of the member. A rule without selectors, or one that selects the member only by its path or type, does not cover it. Deny rules are unaffected, so a deny matches a member with an opt-in tag as any other. `PermissionRule` and its JSON form are the same as for any other tag.

For a member `Logs.GetRecent` tagged `unfiltered`, with `unfiltered` an opt-in tag:

| Allow rule | Covers `Logs.GetRecent` |
|---|---|
| No selectors | No |
| `Paths = ["Logs.GetRecent"]` or `Types = ["MyApp.Logs"]` | No |
| `Tags = ["unfiltered"]` | Yes |
| `Tags = ["unfiltered"]`, `Paths = ["Logs.**"]` | Yes, and only the members under `Logs` |

Each rule is checked on its own, so a member with two opt-in tags is covered only by a rule naming both; an application that wants one grant per capability gives each member at most one opt-in tag. A role covers the member when one of its own rules or a rule of a role it includes names the opt-in tags. A tag is either opt-out or opt-in, never both, and at most 64 opt-in tags are supported.

### Asking whether a policy may allow an action

`MayAllow(action, tag)` answers whether some allow rule of the policy lists the action and could cover a member with the tag, so an application can derive what to offer from a policy without a member at hand. It ignores deny rules and selectors other than tags, and it is not an authorization check: use `IsAllowed` for a member. With no tag, any allow rule that lists the action counts. With a tag that is not an opt-in tag, a rule counts when it names no tag or names that tag. With an opt-in tag, only a rule that names it counts. A call allocates nothing.

The answer approximates what to offer and is never a substitute for the per-member check. For an opt-in tag, false means no allow rule names it. For another tag, a rule that names a different tag of a member can still allow that member, so false does not mean that no member with the tag is allowed; never use a false answer to skip a check or a filter. A true answer can likewise come from a rule that a deny or another selector narrows to nothing.

## Path patterns

Patterns are parsed with the registry's path parser of the `PathProviderBase` given to `AuthorizationDefinition.Create`, so a segment means what it means to that provider, quoted keys included. The examples use the registry's default provider, whose separator is `.`; a provider with another separator, such as `/`, works the same way with its own separator. Only `*` and `**` are wildcards.

A pattern starts at the configured root and is written like the paths the registry's `TryGetPath` writes, without a leading separator, as in `Home.Kitchen.Temperature`; a pattern that starts with the separator, such as `.Home.Kitchen.Temperature`, or with `.` or `/` under any provider, fails compilation with a message saying to remove it. The path of a member therefore usually compiles as a pattern for that member. Exceptions include a segment or key with leading or trailing whitespace or a control or format character, and a first segment that starts with `.` or `/`, which fail compilation, and a key containing `*`, which is read as a glob. The path of a subject held by a collection or dictionary ends in an index, names no member and fails compilation too.

A pattern matches **member paths**, and only whole ones, like a file glob. A member's path is the path of its subject and the member's segment, joined by the separator: `Home.Kitchen.Temperature` is the member `Temperature` of the subject at `Home.Kitchen`, and `Volume` a member of the root. The pattern of a subject's path, `Home.Kitchen`, therefore names the member `Kitchen` of `Home`, the property holding the kitchen, and none of the kitchen's own members.

A member's segment is:

- For a property, its segment as the provider spells it (`TryGetPropertySegment`), or its `BrowseName` when the provider excludes it, so a member the provider leaves out of paths still has a name a rule can match. This widens allow rules too: when a provider maps one property's segment to `Secret` and excludes another property whose `BrowseName` is `Secret`, an allow on `Secret` grants both, and any allow pattern that matches an excluded member's `BrowseName`, such as `*`, `**.Secret` or a segment glob, grants that member.
- For an attribute, the same, so attribute paths follow the registry's path syntax, which spells an attribute by its name alone unless the provider maps it: the attribute `Unit` of `Temperature` is `Home.Kitchen.Unit`, an attribute `Source` of that attribute `Home.Kitchen.Source`, and the members of a subject held by an attribute `Probe` are `Home.Kitchen.Probe.IsOn`. Attributes of the same name on different properties of one subject therefore share a path, and a deny on `Home.Kitchen.Temperature.**` covers `Temperature` and the subjects it holds but none of its attributes. As in the registry, a path passes an attribute only while the provider includes the attribute and the property it belongs to, recursively (`PathProviderExtensions.IsPropertyEffectivelyIncluded`), so when `Temperature` is excluded, the subject held by `Probe` has no path; see [Subjects with several paths](#subjects-with-several-paths).

| Pattern | Matches |
|---|---|
| `Home.Kitchen` | the member `Kitchen` of `Home`, the property holding the kitchen; none of the kitchen's members |
| `Home.Kitchen.Temperature` | that one member |
| `Home.Kitchen.*` | every member of the kitchen, attributes of every level included, but not the members of the subjects it holds; `*` alone is exactly one segment |
| `Home.Kitchen.**` | every member of the kitchen and of every subject below it, and `Kitchen` itself, since `**` is zero or more segments |
| `Home.**.Temperature` | every member `Temperature` at any depth under `Home` |
| `Home.Kitchen.Light*` | `LightA`, `Lights`, ...; `*` inside a segment is a glob over the segment text |
| `Line.Machines[*].**` | every member of every item of the collection or dictionary and below; the glob covers the index text, so `Machines[CNC*]` works |
| `Line.Machines.**` | the same, and the member `Machines` itself: a pattern segment without an index matches a path segment with or without one |
| `*` | every member of the configured root |
| `**.Temperature` | every member `Temperature` wherever it is, also on a subject none of whose paths can be listed, see [Location-independent patterns](#location-independent-patterns) |
| `**` | every member, the same as no `Paths` |
| `*.**` | every member of every subject that has a listed path, members the provider excludes included, through their `BrowseName`; unlike `**`, an allow with it does not match a member of a subject none of whose paths can be listed, see [Subjects with several paths](#subjects-with-several-paths) |

A member has no index, so a pattern whose last segment has an index, such as `Line.Machines[CNC1]`, would match no member; it fails compilation, so that a deny cannot silently match nothing. A rule for a branch ends in `**`: a deny on `Line.Machines[CNC1].**` covers the machine's members and everything below, and `Line.Machines[CNC1].*` only the machine's own members.

Compilation cannot catch every pattern that matches nothing, because it does not see the graph. Besides a misspelled name, the case to know is the bare key of an `[InlinePaths]` entry as the last segment. The registry builds the path of the subject at `Security.Roles[Reader]` as `Security.Reader`, but the member holding that subject is `Roles`, so the pattern `Security.Reader` names no member: it compiles, matches nothing, and as a deny denies nothing. Write `Security.Reader.**` for the subject and everything below it. An application that lets people write patterns can check each pattern against its graph and warn about one that matches no member.

- A pattern matches the spellings the path provider builds plus the bare key of an `[InlinePaths]` entry, so `Security.FullReader.Name` and `Security.Roles[FullReader].Name` both match and `Security.Roles.**` covers every key. A provider that also resolves other spellings, such as names in another case, is matched only in the spelling it builds. A deny matches every structural spelling of a key, the explicit form always and the bare key whenever it is one non-empty name without the separator or the index-open character that differs from the property's own segment, whether or not a property shadows that spelling: a deny on `Security.Reader.**` also covers `Security.Roles[Reader]` while a declared property `Reader` of `Security` shadows the bare key, and keeps applying when such a property is added later. An allow matches only the spellings that resolve. A pattern segment with an index never matches the bare spelling, which is a name only.
- Segment text is taken as written, and a segment name or index with leading or trailing whitespace, such as `Home. Kitchen`, fails compilation; a quoted key may contain inner spaces, as in `Rooms['Living Room'].*`.
- An empty segment, from a doubled or trailing separator as in `Home..Kitchen` or `Home.Kitchen.`, fails compilation, since the parser would otherwise skip it.
- Other separators are ordinary text, as they can be in an `[InlinePaths]` key, so under the default provider `Home/Kitchen` is the single segment `Home/Kitchen`, and a pattern written for a provider with another separator without its leading separator, such as `Home/Kitchen/**`, compiles as one segment that usually matches no member. A pattern that starts with `.` or `/` fails compilation under every provider, so `/Home/Kitchen/**` written for a `/` provider is caught.
- Quoting a key does not make `*` literal: `Machines['CNC*']` is still a glob.
- `**` with an index, as in `**[A*].Name`, is an ordinary glob over exactly one segment.

### Location-independent patterns

`**` alone, and `**` followed by one segment without an index, such as `**.TurnOn`, `**.Set*` or `**.*`, depend only on the member's own segment; consecutive `**` count as one, so `**.**.TurnOn` is one too. They are matched against that segment without listing the paths of the member's subject, so they match whether or not those paths can be listed and never fail closed: a deny on `**.TurnOn` denies every member `TurnOn` and nothing else, also on a subject none of whose paths can be listed, and an allow on it matches there too. `**` alone, `**.*` and `**.**` mean the same as no `Paths`. Such a pattern selects a member by its segment wherever it is, alone or together with `Types` and `Tags`, and costs no more than they do.

A rule's `Paths` matches when any of its patterns matches, so a rule can mix location-independent patterns with others; it lists paths only when no location-independent pattern matched.

### Subjects with several paths

The policy enumerates every path of a member's subject, at most 64, and an allow rule with paths matches through any of them. When the paths cannot all be listed, allow rules match only through the paths that were listed, and a deny rule matches as soon as one of its patterns that depend on the location could match the member, that is, its last segment is `**` or matches the member's segment. Denies with paths fail closed this way: `Line.**` denies every member of such a subject, `Line.**.Secret` only its members `Secret`. Location-independent patterns are not affected, see [Location-independent patterns](#location-independent-patterns). The paths cannot all be listed when:

- a path passes a property the path provider excludes, or an attribute of an excluded property, through which the registry builds and resolves no path either;
- a path passes an `[InlinePaths]` key that resolves neither bare nor in the explicit form, or an `[InlinePaths]` property without an index whose own segment another property shadows, for which the registry builds no path either;
- a chain ends at a parentless subject other than the configured root, or no chain reaches the configured root;
- the registry no longer holds the registration of the subject;
- the registry changed during every attempt to list the paths as of one instant, anywhere in the graph, in which case no path is listed at all;
- more than 64 paths exist; or
- the parents are too densely connected for the search budget of 64 parent links per allowed path.

A path deny that fails closed this way still needs its other selectors to match, so giving it one, such as a type or a tag, or ending its patterns in a segment other than `**`, keeps it from denying members it was not written for.

Pass the graph's root subject to `AuthorizationDefinition.Create`. A path starts at that exact instance while it is registered and has no parents. Its own members have one-segment paths. An ordinary child that loses its last parent during a detach cannot become a new root. If the configured root acquires a parent, no path can end at it until it is parentless again. A subject that does not reach the configured root is never reachable, so never readable, and its paths cannot all be listed, as described above.

### Known limits

- A subject held more than once in one collection or dictionary, such as one light at two keys, has a single parent in the registry, at the first position or key. Its members match only through that path, so a deny written for the other key does not apply to them. This is a limitation of the registry and is to be fixed there; until then, deny such a subject with a pattern that covers both keys, such as `Home.Kitchen.Lights.**`, or with another selector.
- A deny with paths applies where a subject is now. A principal allowed to change the structure of the graph, by moving a subject, re-keying a dictionary entry, reordering a collection or adding a subject a second time to a collection, can take a subject out of a denied branch. A deny with paths is reliable only while such writes are restricted, so select secrets with `Types`, `Tags` or a `**.Name` pattern, which do not depend on where a subject is.
- If the fallback context of a subject that a property still holds is removed, the registry can miss that parent (#917), and a deny with paths does not apply through it. Select such subjects with `Types`, `Tags` or a location-independent pattern.

## Usage

In this example, `applicationRoot` is the subject instance that owns the graph containing `Home`.

```csharp
var execute = new PermissionAction("execute");
IMemberTagProvider tagProvider = new MyTagProvider();       // maps your markers to tags and declares them
PathProviderBase pathProvider = DefaultPathProvider.Instance; // the provider your paths are built with

var roles = new[]
{
    new AuthorizationRole
    {
        Name = "Reader",
        Allow = [new PermissionRule { Tags = ["state"], Actions = [PermissionAction.Read] }]
    },
    new AuthorizationRole
    {
        Name = "LightOperator",
        Includes = ["Reader"],
        Allow = [new PermissionRule { Types = ["MyApp.Devices.ILight"], Paths = ["**.TurnOn", "**.Brightness"], Actions = [PermissionAction.Write, execute] }],
        Deny = [new PermissionRule { Paths = ["Home.Bedroom.**"], Types = ["MyApp.Devices.ILight"], Actions = [PermissionAction.Write, execute] }]
    }
};

PermissionRule[] systemDeny = [new() { Tags = ["secret"], Actions = [PermissionAction.Read, PermissionAction.Write] }];

// Rebuild when the roles or the configured root change.
var definition = AuthorizationDefinition.Create(
    roles, systemDeny,
    knownActions: [PermissionAction.Read, PermissionAction.Write, execute],
    pathProvider, root: applicationRoot, tagProvider: tagProvider);

// Once per distinct set of role names.
var policy = definition.Compile(["LightOperator"]);

policy.CanRead(member);                // read
policy.IsAllowed(member, execute);     // any known action
policy.IsReadable(registeredSubject);  // readable as a subject
```

Each definition serves one graph. All policies compiled from it use the same root instance. An application without tags passes a tag provider that returns an empty array for every member and declares no tags, so a rule that names a tag fails compilation instead of never matching.

`IsAllowed(new MemberDescription(parent, tags, segment), action)` answers the question for a member that the registry does not hold yet, such as a dynamic property that its first write adds, without adding it: a permission check should never change the graph. The description gives what the policy would otherwise read of the member, its tags and its path segment; types and paths come from the subject that would hold it. The answer is the one about the added member as long as the tags and segment are what the tag and path provider give that member, so derive them in one place and test them against the added member.

`IsAllowed`, `Explain(member, action)` and `MayAllow` throw `ArgumentException` for an action that was not among the known actions of the definition, except on `DenyAll`, which answers no.

A default `ImmutableArray` passed to `Create` or `Compile` reads as empty, so a principal whose role names were never set gets no roles and is denied everything.

### Compile errors

`AuthorizationDefinition.Create` throws `AuthorizationException` for what concerns every principal, and `Compile` for what concerns the roles of one principal; the message names the role wherever there is one, and "the system rules" for a system deny rule:

- `Create`, for the names of all roles: a role that is null, has no name, has a name with leading or trailing whitespace or a control or format character, or has a name defined more than once.
- `Create`, for the known actions: one without a name, one with leading or trailing whitespace or a control or format character, or more than 64 in total.
- `Create`, for the tags the tag provider declares: one without a name, one with leading or trailing whitespace or a control or format character, one that is both an opt-out and an opt-in tag, or more than 64 opt-in tags.
- `Create`, for the system deny rules, and `Compile`, for the rules of the principal's roles and every role they include: a rule that is null, has no actions, names an unknown action, names a tag the tag provider declares neither as an opt-out nor as an opt-in tag, or has a selector value that is empty, has leading or trailing whitespace or contains a control or format character, a type that is not a full type name as described for `Types` under [Model](#model), or a path pattern that starts with the provider's separator, is malformed, has an empty segment, has a segment with leading or trailing whitespace, or matches no member because its last segment has an index.
- `Compile`, for the principal's role names and the includes of their roles: an unknown or empty name or one with leading or trailing whitespace or a control or format character (an include is reported with the including role), a cycle of includes, or includes nested more than 64 levels deep.

### Failures and explanations

Give a principal `AuthorizationPolicy.DenyAll` when the definition cannot be created or its policy cannot be compiled, which denies every action, known or not; a policy must never partially apply. A role with an invalid rule or include fails only the principals that hold or include it; the others compile from the same definition.

`Explain(member, action)` returns a `PermissionDecision` naming the first allowing and the first denying role and rule, in the order of the principal's roles and every role they include, included roles first, with the system deny rules last. When a system deny rule denies first, `IsDeniedBySystem` is true, `DeniedBy` is null and `DeniedByRule` is that rule. When at least one allow rule matched the member by its selectors and every such rule was rejected only because it does not name an opt-in tag of the member, `UncoveredOptInTag` names that tag (the first such tag of the first such rule), so a tester can say which tag a rule must name; otherwise it is null. `ExplainReadable(subject)` returns a `ReadDecision`: whether the subject is readable (`IsReadable`), whether it is reachable through readable subject-holding properties (`IsReachable`, determined also when none of its members is readable), whether it has a readable member (`HasReadableMember`) and, when it is not reachable, the unreadable subject-holding property on the way in `DeniedProperty`. `DeniedProperty` is null when the subject is reachable and also when the walk meets no unreadable link, as for subjects that only hold each other in a cycle without a root. `IsReadable(subject)` does not walk to the root for a subject without a readable member, so only `ExplainReadable` tells whether such a subject is reachable. Both are for user interfaces and tests, not hot paths. They return whole roles and rules and the live subject-holding property, so show them only to principals who may see the policy and the graph.

## Performance and threading

A definition and a compiled policy are immutable and safe to share across threads. Path and subject read checks read parent links and current registrations at one registry structure version, retrying while the registry changes. If it changes throughout all attempts, anywhere in the graph, no paths are available for matching, and the subject is neither readable nor reachable, with neither a readable member nor a denied property; a subject that the registry of its context does not hold is answered the same way. Tags, member segments and which `[InlinePaths]` spellings resolve are read live rather than as of that instant, so an allow using a bare key can still match while a property that shadows the key is being added; a deny matches the structural spellings either way. The common questions allocate nothing, path rules over a chain of single parents included; the exceptions and the measured allocations are in the [design](design/authorization.md#performance). Path patterns that depend on the location are the expensive selector: a deny rule with only such patterns makes a member that an allow matched enumerate its subject's paths to prove the deny does not apply, whenever a pattern's last segment is `**` or matches the member's segment. Give a path deny rule another selector (a type or a tag) or end its patterns in a segment other than `**` when you can, use a location-independent pattern such as `**.Secret` where the location does not matter, and put path rules into the roles that need them rather than into a reusable base role. Callers that evaluate many members of one subject, such as a tree browser, should keep their own memo of `IsReadable(subject)` for one pass and discard it after, since the policy caches no paths between calls. `IMemberTagProvider.GetTags` is called on every evaluation of a rule with tags and, when the definition has opt-in tags, once per question in which an allow rule matched by its selectors other than location-dependent path patterns, possibly concurrently, so it should return cached arrays; it must never return a default array, for which evaluation throws `InvalidOperationException` naming the provider.

## JSON

Rules and roles are plain records, written with the property names and options of the serializer, and each `PermissionAction` as its name. Read and write stored roles with `JsonSerializerOptions.Strict`:

```csharp
var json = JsonSerializer.Serialize(role, JsonSerializerOptions.Strict);
var stored = JsonSerializer.Deserialize<AuthorizationRole>(json, JsonSerializerOptions.Strict);
```

```json
{ "Name": "LightOperator", "Deny": [{ "Paths": ["Home.Bedroom.**"], "Types": ["MyApp.Devices.ILight"], "Actions": ["write", "execute"] }] }
```

A missing list or selector reads as empty, with reflection and with a source-generated context alike. Under any options, reading throws `JsonException` for an unknown property, so a misspelled `Deny` cannot drop a role's deny rules and a misspelled selector cannot widen an allow rule, for `null` in place of a list, and for a role without a name. Only strict options also reject a repeated property. Otherwise its last value wins without an error, so a repeated `Paths` can make an allow rule apply everywhere or a repeated `Deny` drop deny rules. To reject it under other options, such as `JsonSerializerOptions.Web` for camelCase names, set `AllowDuplicateProperties = false`. A `null` inside a list is read and fails compilation.

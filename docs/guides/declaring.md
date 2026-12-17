---
navigation_title: Declaring rules
description: Declare a type's rules as one chain, check the values it holds, and choose which rules run on them.
---

# Declaring rules

A rule can be a field of its own, or one link in a chain that declares them all. Both end in the same `ConstraintSet<T>`.

## One chain for a type

```csharp
[Constraints<Board>]
public static partial class BoardConstraints
{
	public static readonly ConstraintSet<Board> Rules = Constraints<Board>.Define
		.Unique(b => b.Items, i => i.Id)
			.Configure(rule => rule.AsSingleViolation("Item ids are unique."))
		.Monotonic(b => b.Version, MonotonicDirection.NonDecreasing)
		.Idempotent(b => b.ClearDone())
		.OrderIndependent(b => b.Items, (b, items) => b with { Items = items }, b => b.Summary);
}
```

The generator adds `BoardConstraints.All`, as it does for fields.

| Method | What it declares |
|---|---|
| `Must(predicate, message)` | True in every state. |
| `When(guard).Must(requirement, message)` | True when the guard holds. |
| `Each(items, predicate, message)` | One violation per item that fails. `message` is a string, or a function of the item, with an optional `at` that gives the item's source location. |
| `EachCheck(items, (root, item) => violations)` | Every item is checked by code that returns its own violations, of any severity. |
| `Check(root => violations)` | A rule that yields its own violations. Nothing says what to call it: add `.Configure(rule => rule.Named("…"))`. |
| `Unique(items, key)` | No two items share a key. Also takes a `comparer`, `at`, and `describe` or `describeGroup` to write the message per key. |
| `MonotonicPerKey(items, key, value, direction)` | Each item's value only moves one way across a change, items matched by key. |
| `Monotonic`, `Idempotent`, `Conserves`, `OrderIndependent` | The same arguments as on `Constraints<T>`. |
| `Transitions(select).Allow(from, to)` | The legal moves. |
| `Nested`, `Use` | The rules of the values the type holds. See below. |
| `Add(rule, name)` | A rule from any other factory. |
| `Configure(rule => …)` | Changes the rule just before it, and only that one. |

### Rule ids

A chained rule has no field name, so its id comes from what it declares.

| Rule | Id |
|---|---|
| `Must(…, "Every title is valid.")` | `every-title-is-valid` |
| `Unique(b => b.Items, i => i.Id)` | `items-unique-id` |
| `Monotonic(b => b.Version, …)` | `version-never-decreases` |
| `Idempotent(b => b.ClearDone())` | `clear-done-idempotent` |
| `Each(b => b.Items, …, item => $"…")` (a message built from the item) | `items-each` |
| `EachCheck(b => b.Items, …)` | `items-each-check` |
| `MonotonicPerKey(b => b.Entries, e => e.Key, e => e.Updated, …)` | `entries-updated-never-decreases` |
| `Check(…)` | none: name it with `Configure` |

The generator also writes them as constants, such as `BoardConstraints.Ids.VersionNeverDecreases`.

An id taken from a message changes when you reword the message. Pin it with `.Configure(rule => rule.Named("titles-valid"))`. Two rules with one id are a build error (`NECG040`).

## One violation for many offenders

`Unique`, `Each` and the other collection rules report every offender. `AsSingleViolation(message)` reports one instead. `ConstraintReport.Rejected` still lists each offender.

## Values inside a value

A `[Constraints]` type also checks what it holds: a member, a nullable member, the items of a collection and the values of a dictionary. The member's type needs a set of its own.

```csharp
[Constraints]
public sealed partial record Line(string Sku, int Quantity)
{
	public static readonly Constraint<Line> HasQuantity = Constraints<Line>.Always(l => l.Quantity > 0, "A line has a quantity.");
}

[Constraints]
public sealed partial record Basket(IReadOnlyList<Line> Lines, int Version);
```

```text
lines / has-quantity [Lines[1]]: A line has a quantity.
```

A nested violation carries three things:

| Property | Value | Meaning |
|---|---|---|
| `ConstraintId` | `lines` | The rule of the outer set. |
| `NestedConstraintId` | `has-quantity` | The rule of the item. |
| `Member` | `Lines[1]` | Where it broke. |

### Choosing which rules run

| You want | Write |
|---|---|
| Another set for one member | `Nested(b => b.Items, StrictItemRules.All)` |
| Another set for a type, wherever it sits | `Use(StrictItemRules.All)` in the chain |
| No check of one member | `[ConstraintIgnore]` on the property |
| No checks of members at all | `[Constraints(ValidateNested = false)]` |

`Nested` wins over `Use`, and `Use` wins over the type's own set. When two sets use the same type, the outer set wins.

Two companion classes for one type leave the generator with no way to choose. It runs neither and warns (`NECG041`) until you name one with `Nested` or `Use`.

### What is not reached

- Only public stored properties are followed, including positional record properties. Fields are not.
- A list of lists is not followed.
- A member typed as a base class or interface runs no subtype's rules.
- A companion set in a referenced assembly is not found. Name it with `Nested` or `Use`.
- Rules about a change, such as `Monotonic` and `Transitions`, do not run on nested values.
- `Use` reaches deeper values through the sets above them. A type with no set of its own is reached only as a direct member of the class that says `Use`.

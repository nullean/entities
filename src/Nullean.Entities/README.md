# Nullean.Entities

![Nullean.Entities](https://raw.githubusercontent.com/nullean/entities/main/docs/images/png/entities-social-card.png)

**Write each rule of your domain type once, and have every code path, every caller and every test hold to it.**

[![NuGet](https://img.shields.io/nuget/v/Nullean.Entities?style=flat-square)](https://www.nuget.org/packages/Nullean.Entities)

A guard clause protects one call site. A second path into the same operation needs a second copy of the guard, and a forgotten copy fails nothing at compile time: the rule silently stops applying.
`Nullean.Entities` makes a rule a named value (`Constraint<T>`), gathers the rules of a type into a `ConstraintSet<T>`, and checks them when you validate a value, when you apply a change, and when you build a value.
It is the base of the family: `Nullean.Entities` has no dependency beyond the BCL (no `System.Reactive`, no `CsCheck`), is trim and AOT clean, and the other packages ([Reactive](https://www.nuget.org/packages/Nullean.Entities.Reactive) for event streams, [CsCheck](https://www.nuget.org/packages/Nullean.Entities.CsCheck) for generated tests) are optional layers on top.
The `[Constraints]` source generator ships inside this package as an analyzer, so there is nothing else to install for it.

## Install

```bash
dotnet add package Nullean.Entities
```

The package targets `net10.0` and `net11.0`. Nothing else is required: the generator that powers `[Constraints]` and `[Constraint]` is in the same package under `analyzers/dotnet/cs`, and it reaches any project that references this one.

To have the rules tested for you, add the test-side package to a test project:

```bash
dotnet add package Nullean.Entities.CsCheck
```

## Quick start

Declare the rules of an order once, next to the type. `[Constraints]` collects every static `Constraint<Order>` field of the class into `OrderConstraints.All`, so a rule you add later cannot be forgotten.

```csharp
using Nullean.Entities;

public enum OrderStatus { Pending, Confirmed, Shipped, Cancelled }

public sealed record Order(Guid Id, OrderStatus Status, IReadOnlyList<string> Lines);

[Constraints<Order>]
public static partial class OrderConstraints
{
	public static readonly Constraint<Order> MustHaveLines =
		Constraints<Order>.Always(o => o.Lines.Count > 0, "An order must have at least one line.");

	public static readonly Constraint<Order> LegalStatusTransitions = Constraints<Order>
		.Transitions(o => o.Status)
		.Allow(OrderStatus.Pending, OrderStatus.Confirmed)
		.Allow(OrderStatus.Confirmed, OrderStatus.Shipped)
		.Allow(OrderStatus.Pending, OrderStatus.Cancelled)
		.Allow(OrderStatus.Confirmed, OrderStatus.Cancelled);
}
```

The class is `partial` because the generator adds the `All` property to it. A constraint is named after its field in kebab-case (`MustHaveLines` becomes `must-have-lines`), and that name is the `ConstraintId` of its violations.

Check a value you already have:

```csharp
var order = new Order(Guid.NewGuid(), OrderStatus.Pending, []);

foreach (var v in OrderConstraints.All.Validate(order))
	Console.WriteLine($"{v.ConstraintId}: {v.Message}");
```

```text
must-have-lines: An order must have at least one line.
```

Now the main use: propose a change and let the set accept or refuse it. `Apply` runs the mutation, checks every rule against the result (and the previous value, for `Transitions`), and returns the new value only if all rules pass. The original is never touched.

```csharp
Result<Order> result = OrderConstraints.All.Apply(order, o => o with { Status = OrderStatus.Shipped });

Console.WriteLine(result.Match(
	ok => "ok",
	violations => string.Join(" | ", violations.Select(v => $"{v.ConstraintId}: {v.Message}"))));
```

```text
must-have-lines: An order must have at least one line. | legal-status-transitions: legal-status-transitions does not allow the transition from Pending to Shipped.
```

Both rules reported, because every rule runs. Every caller that goes through `OrderConstraints.All.Apply` gets the same answer: the rule cannot drift between `Confirm`, `ConfirmAsync` and a bulk job.

The same attributes you already put on a model count as rules. The generator reads `[Required]`, `[Range]`, `[StringLength]`, `[MaxLength]`, `[MinLength]`, `[Length]`, `[RegularExpression]`, `[EmailAddress]`, `[Url]`, `[Phone]`, `[Base64String]`, `[CreditCard]`, `[FileExtensions]`, `[AllowedValues]`, `[DeniedValues]`, `[Compare]` and `[EnumDataType]` with no opt-in:

```csharp
using System.ComponentModel.DataAnnotations;
using Nullean.Entities;

[Constraints]
public sealed partial record SignUp([Required] string Name, [Range(18, 120)] int Age, [RegularExpression("^[A-Z]{3}-[0-9]{3}$")] string Reference);

foreach (var v in SignUp.Constraints.Validate(new SignUp("Ada", 12, "ABC-123")))
	Console.WriteLine($"{v.ConstraintId} [{v.Member}]: {v.Message}");
```

```text
age-range [Age]: The field Age must be between 18 and 120.
```

### See the rules tested for you

Rules are also test oracles. With `Nullean.Entities.CsCheck`, one test method runs one generated test per kind of rule you declared, using the operations of `Order` itself (every public method that returns an `Order`) and a generator of orders you supply. This is the [Quickstart example](https://github.com/nullean/entities/tree/main/examples/Nullean.Entities.Quickstart) (the test uses TUnit):

```csharp
using CsCheck;
using Nullean.Entities.CsCheck;
using Nullean.Entities.Quickstart;

public class QuickstartTests
{
	// Orders in every state, so every rule has something to attack. See the repository for the generator.
	private static readonly Gen<Order> Orders = /* ... */;

	public static AutoTest<Order> Auto() => AutoTest.For(OrderConstraints.Instance, Orders);

	public static IEnumerable<Func<AxisCase>> Axes() => Auto().AsDataSource();

	[Test]
	[MethodDataSource(nameof(Axes))]
	public Task EveryDeclaredAxisHolds(AxisCase axis) => axis.RunAsync();
}
```

When an operation breaks a rule, the failure names the rule, the operation, the smallest input that breaks it, and a seed to replay it:

```text
Invariant failed.

Rule broken   total-never-negative: An order total is never negative.
Operation     AddRawLine()
Started from  Order { Lines = [], Status = Pending, Version = 0, Total = 0, Label = "" }
Produced      Order { Lines = [OrderLine { Sku = "fig", Quantity = 1, Price = -5 }], Status = Pending, Version = 0, Total = -5, Label = "fig" }

Smallest case found, after 1 shrink. To run this case again: .Seed("9Rmf9J10O1j6")
```

The kind of rule decides the test: a state rule becomes an invariant test, `Idempotent` a retry test, `Monotonic` a never-goes-backwards test, and so on. See [the nine axes](https://entities.nullean.net/axes/).

## What you get

**Declare a rule** (all on `Constraints<T>`)

| API | Use it when |
|---|---|
| `Always(predicate, message?)` | A condition must hold in every state. Omit the message and the violation names the rule and carries the offending value as `Violation.Evidence`. |
| `Always(selector, predicate)` | The rule is about one member; the violation carries `Violation.Member`. |
| `Check(check)` | The message depends on the value, or the rule is not a plain predicate. |
| `When(guard).Requires(requirement)` | A rule applies only in some states. |
| `Transitions(selector).Allow(from, to)` | A value (usually an enum) may only move along listed edges. |
| `Idempotent`, `Monotonic`, `Conserves` | The rule is about doing a step twice, a value that never goes backwards, or a quantity that is preserved. |
| `Unique`, `References`, `Acyclic`, `NoChains`, `Each`, `OneOf`, `CountBetween`, `AtMostOne`, `ExactlyOne`, `AllOrNone`, `InOrder`, `Sorted`, `NoPrefixes` | The rule is about a collection or a graph; each reports every offender. |
| `NotOlderThan`, `NotInFuture` | The rule depends on the clock; they take a `TimeProvider`. |

**Group and run rules**

| API | Use it when |
|---|---|
| `Constraints<T>.Define` … `.Configure(…)` | You declare all of a type's rules as one chain. |
| `Nested(member, set)`, `Use(set)` | You choose the rules for the values a type holds. |
| `[Constraints]`, `[Constraint]`, `[Constraints<T>]`, `[ConstraintIgnore]` | The generator builds the `ConstraintSet<T>` for you, so the list cannot drift from the fields. |
| `ConstraintSet.From(...)`, `Merge`, `Pair`, `Map` | You build, join or lift sets by hand. |
| `set.Validate(value)` | You check a value you have. |
| `set.Apply(current, mutation)`, `ApplyDetailed`, `ApplyOrThrow`, `ApplyAsync` | You propose a change and commit only if every rule holds. |
| `set.Validated(value)`, `set.Ensure(value)` | You build a value in a factory that cannot return an invalid one. |
| `ConstrainedValue.For(x).Enforce(set)` | A single value keeps a `Current` that only changes through `Apply`. |
| `set.WithSeverity`, `Strict()`, `Without` | A profile over a shared set, without touching the shared rules. |

**Model time and lifecycles**

| API | Use it when |
|---|---|
| `Temporal<TEvent>`, `TemporalRuleSet`, `Trace.Check`, `MonitorAsync` | A rule is about sequences and deadlines, with no Rx. |
| `ManualTimeProvider` | A test controls the clock instead of sleeping. |
| `StateMachine<TState, TTrigger>` | States are values moved by triggers; Mermaid in and out. |
| `StateMachine<TState>` | Each state is its own type with data; graph checks at startup. |

## Pitfalls and limits

- `Transitions`, `Monotonic` and `Conserves` compare a value with its previous one, so only `Apply` (or `Check(before, after)`) runs them. `Validate` never does.
- `Apply` treats a mutation that changes nothing as `Ok` and runs no rule. Use `ApplyDetailed` where "nothing happened" is an error.
- `[Constraints]` and `[Constraint]` need a `partial` type (and `partial` containing types) and `static` members. A mistake is a build error (`NECG001` and its siblings) that generates nothing for that type, not a warning.
- Check values in a factory (`Validated`), not in a constructor: `with` copies and deserialisers bypass constructors, and a constructor that reads a static rule set depends on static initialisation order.
- Constraints are synchronous. A rule that needs a service call is a mutation that makes the call plus a constraint on its result.
- A validation attribute the generator does not know (a custom one) gets the warning `NECG010`. Write that rule as a `Constraint<T>`, or mark the property `[ConstraintIgnore]` to say it is on purpose.
- `StateMachine<TState>` finds union and record cases by reflection and is marked `[RequiresUnreferencedCode]`. The rest of this package, including generated constraints, is trim and AOT clean.
- `Nullean.Entities.CsCheck` builds generated data by reflection: use it in tests, not in a published app.
- `Eventually` and `Required()` temporal rules are decided only when the run finishes, so they are for a bounded run.

## Learn more

- [Getting started](https://entities.nullean.net/getting-started/): the Quickstart in five minutes, including how to read the first red test.
- [The nine axes](https://entities.nullean.net/axes/): one page per kind of rule, each with the real failure it prints.
- [Adopting it in an existing codebase](https://entities.nullean.net/guides/adopting/)
- [Testing API reference](https://entities.nullean.net/reference/testing-api/) and [state machines](https://entities.nullean.net/reference/state-machines/)
- [Integration with real services](https://entities.nullean.net/integration/) (ASP.NET Core, DI, options validation, DataAnnotations, Marten, EF Core)
- [Known limitations](https://entities.nullean.net/known-limitations/)
- Source and examples: https://github.com/nullean/entities/tree/main/examples
- Related packages: [Nullean.Entities.CsCheck](https://www.nuget.org/packages/Nullean.Entities.CsCheck), [Nullean.Entities.Reactive](https://www.nuget.org/packages/Nullean.Entities.Reactive), [Nullean.Entities.Extensions.DependencyInjection](https://www.nuget.org/packages/Nullean.Entities.Extensions.DependencyInjection), [Nullean.Entities.AspNetCore](https://www.nuget.org/packages/Nullean.Entities.AspNetCore)
- License: MIT
- Source and issues: https://github.com/nullean/entities


## Reference

The sections below are the full reference for this package.

## Constraints in detail

A `Constraint<T>` is a named rule, built through `Constraints<T>` rather than a public constructor:

```csharp
var alwaysPositive = Constraints<Item>.Always(item => item.Value > 0, "Value must stay positive.");
```

`message` is optional on every builder in this package (`Always`, `Transitions`, `Idempotent`,
`Monotonic`, `Conserves`, `Requires`). Omitted, the violation names the constraint itself — whatever
`.Named(...)` or `[Constraint]`'s generated id gave it (the kebab-case of the member name, `ConstraintName.Of(nameof(field))`) — and attaches the
offending value(s) as `Violation.Evidence`, so a quick rule doesn't need prose until it's worth
writing:

```csharp
public static readonly Constraint<Item> AlwaysPositive = Constraints<Item>.Always(item => item.Value > 0);
// violated: "AlwaysPositive was violated.", Evidence == the offending Item
```

It lives anywhere — a `static readonly` field, a local variable, a constructor parameter. A
`ConstraintSet<T>` is an ordered collection of them, named from the tuple you build it with:

```csharp
var constraints = ConstraintSet.From((nameof(alwaysPositive), alwaysPositive), (nameof(neverOverHundred), neverOverHundred));

IReadOnlyList<Violation> violations = constraints.Validate(new Item(-1));
// violations[0].ConstraintId == "alwaysPositive"
```

`Always(predicate, message)` covers the common fixed-message case. `Constraints<T>.Check(check)` is
the escape hatch for a message built from the value itself:

```csharp
var alwaysPositive = Constraints<Item>.Check(
    item => item.Value > 0 ? [] : [Violation.Error($"Value {item.Value} is not positive")]
);
```

## The problem with guards

A guard in a service method enforces a rule at one call site. Add a second path into the same
operation and the guard has to be copied. Forget to copy it and nothing fails at compile time — the
rule just silently stops applying.

```csharp
// Before: a rule written three ways, in three places, drifting apart
public void Confirm(Order order)
{
    if (order.Lines.Count == 0)
        throw new InvalidOperationException("Cannot confirm an empty order.");
    // ...
}

public async Task ConfirmAsync(Order order)
{
    if (order.Lines.Count == 0)           // same rule, copy-pasted
        throw new InvalidOperationException("Cannot confirm an empty order.");
    // ...
}

public void BulkConfirm(IEnumerable<Order> orders)
{
    foreach (var o in orders.Where(o => o.Lines.Count > 0)) // different expression, same intent
    {
        // ...
    }
}
```

```csharp
// After: one rule, applied at every call site
[Constraints<Order>]
public static partial class OrderConstraints
{
    public static readonly Constraint<Order> MustHaveLines =
        Constraints<Order>.Always(o => o.Lines.Count > 0, "An order must have at least one line.");

    public static readonly Constraint<Order> LegalStatusTransitions = Constraints<Order>
        .Transitions(o => o.Status)
        .Allow(OrderStatus.Pending, OrderStatus.Confirmed)
        .Allow(OrderStatus.Confirmed, OrderStatus.Shipped)
        .Allow(OrderStatus.Pending, OrderStatus.Cancelled)
        .Allow(OrderStatus.Confirmed, OrderStatus.Cancelled);
}

// Every caller uses the same set — the rule cannot drift
var result = OrderConstraints.All.Apply(order, o => o.Confirm());
```

`[Constraints]` auto-discovers every `Constraint<Order>` field on `OrderConstraints` and generates
`OrderConstraints.All` — a `ConstraintSet<Order>`. Add a new field and it's included on the next
build; remove one and it disappears. No list to maintain, no drift between field name and constraint
name.

## Building a value that cannot be invalid

Constraints guard changes (`Apply`) and check values you already have (`Validate`). To make a type that cannot be *created* invalid, put the check in a factory, not in the constructor:

```csharp
public sealed record Money
{
    private Money(decimal amount, string currency) => (Amount, Currency) = (amount, currency);
    public decimal Amount { get; }
    public string Currency { get; }

    private static readonly ConstraintSet<Money> Rules = ConstraintSet.From(
        ("non-negative", Constraints<Money>.Always(m => m.Amount >= 0, "Amount cannot be negative")),
        ("iso-currency", Constraints<Money>.Always(m => m.Currency.Length == 3, "Currency must be a 3-letter code")));

    public static Result<Money> Create(decimal amount, string currency) => Rules.Validated(new Money(amount, currency));
}
```

- `Validated(value)` returns `Ok` unless an `Error` rule is violated (warnings and hints do not reject); `Ensure(value)` is the same but throws `ConstraintViolationException`, for a place where an invalid value is a bug.
- Compose with `Map`, `Bind` and query syntax (`from m in Money.Create(...) from c in Currency.Parse(...) select ...`), which stop at the first failure, or with `Result.Combine(a, b, (x, y) => ...)`, which keeps **every** violation: use it to report all that is wrong with a form at once.
- Why not validate inside the constructor? The rules usually live in a static field of the same type, so a constructor that reads them depends on static initialisation order; and `with` copies and deserialisers go around constructors anyway. Check at the boundary instead: the factory, and `Apply` for everything after.
- `ConstrainedValue.For(x).Enforce(set)` does not check `x`, so a channel can be started over legacy data and repaired through `Apply`. Use `ConstrainedValue.For(set.Ensure(x))` to refuse an invalid start.

## Safe mutation

`Apply` runs a mutation, checks every constraint against the result, and only commits if all of
them pass:

```csharp
Result<Item> result = constraints.Apply(current, item => item with { Value = item.Value + 1 });

var next = result.Match(
    ok => ok,
    violations => throw new InvalidOperationException(violations[0].Message)
);
```

`Apply` treats a mutation that changes nothing as `Ok`. When "nothing happened" matters (skip a
save, skip an audit event), `ApplyDetailed` returns an `ApplyOutcome<T>` — `Applied`, `Noop` or
`Failure` — instead. A no-op runs **no** rule, so an operation where "nothing happened" is itself an error (a hire under a manager who does not exist, a cancel of an order that is not there) should use `ApplyDetailed` and say so: relying on a rule to notice it works only when the edit happens to return a different value. `ApplyOrThrow` is `Apply` without the `Match`. `ConstrainedValue<T>` wraps a single mutable
`Current` value behind the same `Apply` semantics, so a caller can keep proposing mutations without
re-plumbing the constraint set each time:

```csharp
var channel = ConstrainedValue.For(new Item(1)).Enforce(constraints);
channel.Apply(item => item with { Value = 5 });   // Current is now 5
channel.Apply(item => item with { Value = -1 });  // rejected; Current is still 5
```

## Exhaustive constraint sets: `[Constraint]`

Tag every `Constraint<T>` field or property that belongs to one type with `[Constraint]`, and
[`Nullean.Entities.SourceGenerators`](https://github.com/nullean/entities/tree/main/src/Nullean.Entities.SourceGenerators) (bundled into this
package's own nupkg as an analyzer — no separate install) bundles them into a `Constraints`
property automatically:

```csharp
public sealed partial record Item(int Value)
{
    [Constraint]
    public static readonly Constraint<Item> AlwaysPositive = Constraints<Item>.Always(i => i.Value > 0, "...");

    [Constraint]
    public static readonly Constraint<Item> NeverOverHundred = Constraints<Item>.Always(i => i.Value <= 100, "...");

    // Generated: public static ConstraintSet<Item> Constraints { get; } =
    //     ConstraintSet.From((nameof(AlwaysPositive), AlwaysPositive), (nameof(NeverOverHundred), NeverOverHundred));
}
```

A type whose own `[Constraint]` fields target itself also gets `IHaveConstraints<T>` added to its
partial declaration for free, so `Item.Constraints` and generic code written against
`IHaveConstraints<T>` both just work. A separate "spec" companion class tagging someone else's type
gets a nested `TypeConstraints` struct instead, implementing `IConstraintsFor<T>` — a plain instance
interface, not F-bounded and not static-abstract, since the spec class and `T` are different types
and the whole point is a *value* generic code can take as a parameter:

```csharp
public sealed record Order(Guid Id, decimal Total, string? PaymentRef);

public static partial class OrderSpec
{
    [Constraint]
    public static readonly Constraint<Order> TotalNonNegative = Constraints<Order>.Always(o => o.Total >= 0, "...");
}

// Generic code takes the value and infers T from it — no need to know OrderSpec exists:
static ConstraintSet<T> ConstraintsFor<T>(IConstraintsFor<T> spec) => spec.All;

ConstraintsFor(OrderSpec.Instance); // == OrderSpec.All
```

The interface is never on the spec class's own base list, even if you declare it as an ordinary
(non-static) class: `IConstraintsFor<T>.All` is an instance member, and `OrderSpec.All`
is (and stays) `static` either way, so there is nothing on `OrderSpec` itself that could implement it.
A nested `OrderSpec.TypeConstraints` is a zero-size singleton (`readonly struct`, one static field)
that forwards to it instead — one path, regardless of how the spec class is declared. `OrderSpec.Instance`
is itself a forwarding shortcut for `OrderSpec.TypeConstraints.Instance`, generated on the outer class,
so a caller never has to spell out `TypeConstraints` at all. The set can never drift from the fields
actually declared, since there is no separate list to keep in sync and adding a field updates it
automatically.

Generic types are supported (the type parameters are carried into the generated declaration). A type nested in other types is supported when every type around it is `partial` too (the generator re-declares them). Any misused `[Constraint]` member — not static, wrong type,
not partial (or nested in something that is not), or an
inconsistent type argument across members on the same type — refuses to generate anything for that
type at all, rather than silently generating from the valid subset. See
[the generator's own README](https://github.com/nullean/entities/blob/main/src/Nullean.Entities.SourceGenerators/README.md) for the full rules.

### Tagging the type instead of each field: `[Constraints]`

`[Constraint]` is per-member — tag the field, it's included. `[Constraints]` is per-type instead:
put it on the type once, and every static `Constraint<T>`/`ReactiveConstraint<TEvent>`-typed field or
property declared directly on it is picked up with no tagging at all:

```csharp
[Constraints<Order>]
public static partial class OrderConstraints
{
    public static readonly Constraint<Order> TotalNeverNegative = Constraints<Order>.Always(o => o.Total >= 0);
    public static readonly Constraint<Order> CancelIsIdempotent = Constraints<Order>.Idempotent(o => o.Cancel());

    // Generated: OrderConstraints.All (ConstraintSet<Order>), from both fields above —
    // neither needed [Constraint]. Add a third static Constraint<Order> field and it's included
    // automatically on the next build; forget to make it static, or declare the type non-partial,
    // and the build fails the same way an [Constraint] mistake would (NECG001 etc.) — see the
    // generator's own README for the full diagnostic list.
}
```

`[ConstraintIgnore]` is the per-member opt-out, for the rare private helper that builds a constraint
but shouldn't be counted as one of the type's own rules:

```csharp
[Constraints<Order>]
public static partial class OrderConstraints
{
    [ConstraintIgnore]
    private static readonly Constraint<Order> BuildingBlock = Constraints<Order>.Always(o => o.Total >= 0);

    public static readonly Constraint<Order> TotalMatchesLines = /* ...composes BuildingBlock with something else... */;
}
```

A type using `[Constraints]` doesn't also need `[Constraint]` on its own members — if both appear,
the explicit tag is simply redundant (already found by auto-discovery), never double-counted.

### One chain for every rule

`Constraints<T>.Define` declares a type's rules in one static `ConstraintSet<T>`, with ids worked out from the rules (`items-unique-id`, `version-never-decreases`). `Configure` changes the rule just before it. Every rule shape has a chain method, so nothing needs `.Add(...)` (which stays for a rule from any other factory): `Each` (a message built from the item, with a location), `EachCheck`, `Check`, `MonotonicPerKey` and `Unique` with a comparer, a location and per-key messages.

```csharp
[Constraints<Board>]
public static partial class BoardConstraints
{
	public static readonly ConstraintSet<Board> Rules = Constraints<Board>.Define
		.Unique(b => b.Items, i => i.Id)
			.Configure(rule => rule.AsSingleViolation("Item ids are unique."))
		.Monotonic(b => b.Version, MonotonicDirection.NonDecreasing)
		.Idempotent(b => b.ClearDone());
}
```

### Values inside a value

A `[Constraints]` type also runs the sets of the types it holds: a member, the items of a collection, the values of a dictionary. The violation's `Member` is the path (`Lines[1]`),
`ConstraintId` is the outer rule (`lines`) and `NestedConstraintId` is the inner one. `Nested(x => x.Items, set)` names another set for one member, `Use(set)` in a chain does so for a type,
and `[ConstraintIgnore]` or `ValidateNested = false` turns it off. See [declaring rules](https://entities.nullean.net/guides/declaring/) for what is not reached.

## Sequential constraints: `Transitions`

`Always` and `Check` only ever see the value being checked. A constraint that depends on what the
value *was* — a legal state-machine transition, a value that must never decrease — needs
`Transitions`, which only `Apply` (never `Validate`) can run, since a standalone instance has no
"previous" to compare against:

```csharp
var validTransitions = Constraints<Order>.Transitions(
    (prev, next) => (prev.Status, next.Status) switch
    {
        (OrderStatus.Pending, OrderStatus.Confirmed) => true,
        (OrderStatus.Confirmed, OrderStatus.Shipped) => true,
        (_, OrderStatus.Cancelled) => true,
        _ => false,
    },
    "Illegal order status transition."
);
```

`When(guard).Requires(requirement)` adds a conditional constraint — violated only when `guard` is
true for the value but `requirement` fails:

```csharp
var paymentRefRequired = Constraints<Order>
    .When(o => o.Status == OrderStatus.Confirmed)
    .Requires(o => o.PaymentRef != null, "PaymentRef is required once an order is confirmed.");
```

### A declarative allow-list: `Transitions<TState>`

Hand-writing a `switch` of legal `(prev, next)` pairs works, but it's tedious and easy to get wrong
(a missed case, a backwards tuple) once there are more than two or three. `Transitions<TState>`
takes a selector and an explicit allow-list instead — one `Allow(from, to)` per legal edge, violated
on any change of the selected value that is not in it. A mutation that leaves the selected value
alone (adding a line to a `Pending` order) is not a transition and is never rejected:

```csharp
var legalTransitions = Constraints<Order>
    .Transitions(o => o.Status)
    .Allow(OrderStatus.Pending, OrderStatus.Confirmed)
    .Allow(OrderStatus.Confirmed, OrderStatus.Shipped)
    .Allow(OrderStatus.Pending, OrderStatus.Cancelled)
    .Allow(OrderStatus.Confirmed, OrderStatus.Cancelled);
```

It converts implicitly to `Constraint<T>`, so it drops straight into a field or a `ConstraintSet.From`
tuple with no extra call. Reach for the predicate-based `Transitions(Func<T, T, bool>, string?)`
overload above instead when a transition's legality depends on more than just the two state values
(for example, a quantity carried on the event) — `Transitions<TState>` is for the common case where
the thing moving through states is a single comparable value, usually an enum.

## Named qualities beyond a plain predicate

> See [the nine axes](https://entities.nullean.net/axes/) and [`Nullean.Entities.CsCheck`](https://www.nuget.org/packages/Nullean.Entities.CsCheck)
> for the full set, including the reactive (`Eventually`) and CsCheck-side (`Metamorphic`) ones.

`Always` and `Check` can express any of these by hand, but naming the quality instead of hiding it
in an arbitrary predicate means a failure says *what kind* of thing broke, not just which rule did:

```csharp
// Idempotent: applying an action once or twice from the same starting value gives the same result
// — the standard f(f(x)) == f(x) law. Point-in-time: Cancel() supplies both "once" and "twice", so
// Validate is enough, no mutation needed.
Constraints<Order>.Idempotent(o => o.Cancel(), "Cancelling twice must leave the order unchanged.");

// Monotonic: a selected value never moves the wrong way across a mutation. Sequential, so it only
// ever fires from Apply — step-scoped by construction, since it's meaningless without a previous
// value. Attach it to the Constraints backing the specific step(s) meant to hold it (e.g. AddLine),
// not a type's whole Constraints set — a step that's allowed to shrink the value (RemoveLine) would
// otherwise wrongly fail it.
Constraints<Order>.Monotonic(o => o.Total, MonotonicDirection.NonDecreasing);

// Conserves: a quantity is preserved across a transition that moves it between two values, not one.
// Sequential, like Monotonic, but by equality instead of ordering — the first shape here that's
// naturally exercised with a pair-valued T rather than a single entity.
Constraints<(Order From, Order To)>.Conserves(p => p.From.Total + p.To.Total, "Moving a line must not create or destroy value.");
```

## `IHaveConstraints<TSelf>`

A type can declare its own constraint set as a static member, using a C# 11 static abstract
interface member — this is what `[Constraint]` generates for you, but it can be written by hand
too:

```csharp
public sealed partial record Item(int Value) : IHaveConstraints<Item>
{
    private static readonly Constraint<Item> AlwaysPositive = Constraints<Item>.Always(i => i.Value > 0, "...");

    public static ConstraintSet<Item> Constraints { get; } = ConstraintSet.From((nameof(AlwaysPositive), AlwaysPositive));
}
```

This is what [`Nullean.Entities.Reactive`](https://www.nuget.org/packages/Nullean.Entities.Reactive)
and [`Nullean.Entities.CsCheck`](https://www.nuget.org/packages/Nullean.Entities.CsCheck) attach to
without this package depending on either of them.

## Time: `TimeProvider`, and temporal rules with no Rx

Everything that needs "now" takes a `TimeProvider` (default `TimeProvider.System`), so a test controls the clock instead of sleeping:

```csharp
static readonly Constraint<Reading> Fresh = Constraints<Reading>.NotOlderThan(r => r.At, TimeSpan.FromMinutes(5));
static readonly Constraint<Reading> NotFromTheFuture = Constraints<Reading>.NotInFuture(r => r.At, tolerance: TimeSpan.FromSeconds(2));

var time = new ManualTimeProvider();                      // virtual time, ships in this package
set.Validate(reading, time);                              // Validate, Apply, ApplyDetailed, ApplyOrThrow and ConstrainedValue.Enforce all take one
time.Advance(TimeSpan.FromMinutes(6));                    // moves the clock and fires every timer that falls due, in order
```

A rule that is about **sequences in time** ("a confirmed order ships within 60 seconds", "never ship after cancelling") needs events,
not a single value. `Temporal<TEvent>` builds those rules, with the same operators as `Nullean.Entities.Reactive` and no Rx:

```csharp
var rules = TemporalRuleSet<OrderEvent>.From(
    ("ConfirmedShips", Temporal<OrderEvent>.After<Confirmed>().Then<Shipped>((c, s) => c.OrderId == s.OrderId).Within(TimeSpan.FromSeconds(60))),
    ("NoShipAfterCancel", Temporal<OrderEvent>.Never<Cancelled, Shipped>((c, s) => c.OrderId == s.OrderId)),
    ("EveryOrderCloses", Temporal<OrderEvent>.Eventually<Shipped>(e => e.OrderId, e => e is Placed)));
```

| You have | Use | You get |
|---|---|---|
| A recorded session, audit log or event-store read | `Trace.Check(events, rules)` over `Timestamped<TEvent>` | A `TraceReport`: every violation with its time and evidence, what is still pending |
| A live `IAsyncEnumerable<TEvent>` | `events.MonitorAsync(rules, time)` | Each verdict change as it happens; deadlines run on the provider's timers |
| Events you push yourself | `new TemporalMonitor<TEvent>(rules, time)`, `.Observe(e)`, `.Changes()`, `.Complete()` | The same, without an enumerable |
| A rule you want to run step by step | `rule.CreateMonitor()`, `.Observe(e, at)`, `.Tick(now)`, `.Finish(at)` | The pure state machine behind all of the above |

```csharp
await foreach (var change in orderEvents.MonitorAsync(rules, TimeProvider.System))
{
    if (change.Verdict.IsViolated) alert(change.Rule, change.Verdict.ViolationAt, change.Verdict.ViolationEvidence);
}
```

Two ordering rules are fixed, because they decide edge cases: a deadline is reached **before** an event at the same instant is considered
(so an event arriving exactly at the deadline is too late), and an event **never answers the obligation it opens**. A violation is reported at
the instant of the deadline, not when it was noticed. `Eventually` and `Required()` are only decided at `Finish`/`Complete`, so they are for a
bounded run.

Not rewritten, kept in agreement: `Nullean.Entities.Reactive` implements the same operators over `IObservable<T>` (Rx schedulers, debounce,
windows) and is the right package when the stream is already Rx. A differential test in the CsCheck test project generates timestamped
traces and requires both to give the same verdict and the same violation time for every operator.

## Async: awaiting a mutation, validating a stream

```csharp
// the mutation awaits something; constraints are checked once it returns, the token is passed through
Result<Order> result = await OrderConstraints.All.ApplyAsync(order, async (o, ct) => await shipping.ShipAsync(o, ct));

var value = ConstrainedValue.For(order).Enforce(OrderConstraints.All);
await value.ApplyAsync(async (o, ct) => await pricing.RepriceAsync(o, ct));          // Current changes only if accepted
await foreach (var outcome in value.ApplyAllAsync(commands)) { ... }                 // IAsyncEnumerable<Func<Order, Order>>, in order

await foreach (var (order, violations) in OrderConstraints.All.ValidateAsync(db.ReadOrdersAsync())) { ... }  // validate a cursor without materialising it
```

`ApplyDetailedAsync` returns the three-way `ApplyOutcome<T>` (`Applied`, `Noop`, `Failure`). Constraints themselves stay synchronous: a rule that
has to call a service is better expressed as a mutation that does the call and a constraint on its result.

## State machines as data

A lifecycle is often a picture first. `StateMachine<TState, TTrigger>` declares it as a value (states, triggers, which trigger moves which
state where, optional timeouts) and nothing more: it does not run your entity, it describes it.

```csharp
var machine = StateMachine
    .Define<OrderStatus, string>(OrderStatus.Pending)
    .Permit("Confirm", OrderStatus.Pending,   OrderStatus.Confirmed)
    .Permit("Ship",    OrderStatus.Confirmed, OrderStatus.Shipped)
    .Permit("Cancel",  [OrderStatus.Pending, OrderStatus.Confirmed], OrderStatus.Cancelled)
    .Build();

machine.Fire(OrderStatus.Pending, "Confirm");            // Confirmed; machine.TryFire(...) for "what if", Permitted(state) for "what can I do"
machine.AsConstraint<Order>(o => o.Status);               // the Transitions allow-list, derived from the diagram
machine.ToMermaid();                                      // stateDiagram-v2
StateMachine.FromMermaid(text);                           // and back: a diagram in the docs can be the specification
```

When the machine depends on the value (a card payment and an invoice follow different diagrams), pick it per value and list the candidates so every edge of each is required:
`Constraints<Payment>.Transitions(p => p.Kind == Kind.Card ? card : invoice, p => p.Phase, card, invoice)`. A value that moves to the other machine is a violation.

`Nullean.Entities.CsCheck` explores a machine (`machine.Spec().Exhaustive()`) and checks a real entity follows it (`machine.ConformTo(...)`).
`Constraint<T>.Map` / `ConstraintSet<T>.Map` lift constraints through a projection while keeping kind, name, guards and edges.

## Declared type-state machines

There are two ways to declare a machine. [State machines as data](#state-machines-as-data) above (`StateMachine<TState, TTrigger>`) is for states that are values: an enum or a string, moved by named triggers. This one is for domains where each state is its own shape — not just an enum value but a type carrying data —
`StateMachine<TState>` declares the graph once and validates it eagerly at startup:

```csharp
public abstract record OrderState
{
    public sealed record Draft : OrderState;
    public sealed record Placed(int Lines) : OrderState;
    public sealed record Confirmed : OrderState;
    public sealed record Shipped : OrderState;
    public sealed record Cancelled : OrderState;
}

public static readonly StateMachine<OrderState> OrderLifecycle = StateMachine<OrderState>.Define(m => m
    .Initial<OrderState.Draft>(s => s.On("Place").To<OrderState.Placed>())
    .State<OrderState.Placed>(s => s
        .On("Confirm").To<OrderState.Confirmed>(when: p => p.Lines > 0)
        .On("Cancel").To<OrderState.Cancelled>())
    .State<OrderState.Confirmed>(s => s.To<OrderState.Shipped>().On("Cancel").To<OrderState.Cancelled>())
    .Terminal<OrderState.Shipped>()
    .Terminal<OrderState.Cancelled>()
);
```

As written this is a *declaration*: the graph, the guards, the diagram and the tests below. Nothing in it says how to build a `Placed` from a `Draft`, so `Fire` cannot run it
(it says so: "declared but cannot be fired"). Give an edge a factory and the same machine is the thing your service runs:

```csharp
public static readonly StateMachine<OrderState> OrderLifecycle = StateMachine<OrderState>.Define(m => m
    .Initial<OrderState.Draft>(s => s.On("Place").To<OrderState.Placed>(_ => new OrderState.Placed(0)))
    .State<OrderState.Placed>(s => s
        .On<int>("AddLines").To<OrderState.Placed>((p, n) => p with { Lines = p.Lines + n })   // takes an argument
        .On("Confirm").To<OrderState.Confirmed>(_ => new OrderState.Confirmed(), when: p => p.Lines > 0)
        .On("Cancel").To<OrderState.Cancelled>(_ => new OrderState.Cancelled()))
    .State<OrderState.Confirmed>(s => s
        .To<OrderState.Shipped>(_ => new OrderState.Shipped())                                  // unnamed: the trigger is "Shipped"
        .On("Cancel").To<OrderState.Cancelled>(_ => new OrderState.Cancelled()))
    .Terminal<OrderState.Shipped>()
    .Terminal<OrderState.Cancelled>()
);

Result<OrderState> placed = OrderLifecycle.Fire(new OrderState.Draft(), "Place");           // Ok(Placed(0))
OrderLifecycle.Fire(new OrderState.Placed(0), "Confirm");                                    // Fail: "'Confirm' is not permitted for this Placed: its guard rejected it"
OrderLifecycle.Fire(new OrderState.Placed(2), "AddLines", 3);                                // Ok(Placed(5))
OrderLifecycle.Permitted(new OrderState.Placed(2));                                          // ["AddLines", "Confirm", "Cancel"]
OrderLifecycle.Transition(new OrderState.Placed(2), "Confirm");                              // Ok(Transitioned(From, "Confirm", To)): the event to publish
```

`Fire` never mutates anything and never throws for a refused transition: the failure carries the reason (wrong case, guard, missing or wrong argument, no factory) and the state it was
attempted on. The factory runs only after the guard held, so it can assume the data the guard checked.

To fire on the aggregate that holds the state, bind the machine to it. The result is the entity, and with a constraint set the new entity is checked against **every** rule, the
sequential ones included (the machine's own rule is one: a change of state made by hand, outside `Fire`, is refused too):

```csharp
public sealed record Order(Guid Id, OrderState State, string? PaymentRef = null);

var binding = OrderLifecycle.For<Order>(o => o.State, (o, s) => o with { State = s });
var rules   = ConstraintSet.Merge(OrderConstraints.All, ConstraintSet.From(("lifecycle", binding.AsConstraint())));
var service = binding.Enforce(rules);

Result<Order> shipped = service.Fire(order, "Shipped");   // Fail if the order has no PaymentRef and a rule says shipped orders need one
```

`Define` throws `StateMachineDefinitionException` (NESM001–NESM004) if the graph fails exhaustiveness,
reachability, dead-end, or trap checks — caught at startup, not buried in a log at runtime.

From a defined machine you get:

```csharp
OrderLifecycle.AsConstraint()  // Constraint<OrderState> — drops into ConstraintSet.From(...)
OrderLifecycle.AsReactive()    // ReactiveConstraint<OrderState> — checks an event stream
OrderLifecycle.ToMermaid()     // Mermaid diagram — paste into your README or docs
OrderLifecycle.Walks()         // Gen<IReadOnlyList<StateMachineStep<T>>> — CsCheck graph walks
OrderLifecycle.RealizedWalks() // Gen<IReadOnlyList<RealizedStep<T>>> — guard-aware walks with real values
```

For enum-shaped state machines, `Constraints<T>.Transitions(selector).Allow(from, to)` stays the right
tool — `StateMachine<TState>` is for the case where each state carries its own data and a guard needs
to inspect it.

## Severity, locations, and what `Apply` rejects

`constraint.WithSeverity(Severity.Warning)` (or `Hint`) sets the severity of a rule's violations, on any shape. `Validate` returns all of them; `Apply` rejects a change only for **errors**, and the
warnings and hints it let through are on `ApplyOutcome.Applied.Notices`. A violation carries `File`, `Line`, `Column` and `Length`; `Unique`, `References`, `Acyclic`, `NoChains`, `KeysMatch` and the
selector form of `Always` take `at:` (a function from the offending item to a `SourceLocation`) so a finding can point back at the line it came from.

More shapes for the references real models use (`Tree.Map` rebuilds an immutable tree bottom-up, for rewriting one; `Acyclic` is iterative, so a chain a million deep is fine): `KeysMatch(a => a.Repositories, r => r.Name)` (a dictionary keyed by its entity's own name), `Tree.Flatten(roots, n => n.Children)` (every node of a
tree, so `Unique` and `References` run across all levels), and `ConstraintSet.Pair(a, b)` / `ConstraintSet.Merge(a, b)` for a rule over two aggregates and for joining sets. `set.Map(project, prefix: "Catalog.")` lifts a set onto a bigger value: pass a prefix when two lifted sets would otherwise have a rule of the same name (names are how a violation, `Probe` and `Laws` tell rules apart).

## DataAnnotations are constraints too

A type with `[Constraints]` (or `[Constraint]` members) gets one generated constraint for each of `[Required]`, `[Range]`, `[StringLength]`, `[MaxLength]`, `[MinLength]`, `[Length]`, `[RegularExpression]`, `[EmailAddress]`, `[Url]`, `[Phone]`, `[Base64String]`, `[CreditCard]`, `[FileExtensions]`, `[AllowedValues]`, `[DeniedValues]`, `[Compare]` and `[EnumDataType]`
on its properties or primary-constructor parameters, with no opt-in and no declared constraint needed. The model you already annotate becomes a set you can
`Apply`, `Probe` and `Laws`:

```csharp
[Constraints]
public sealed partial record SignUp([Required] string Name, [Range(18, 120)] int Age, [RegularExpression("^[A-Z]{3}-[0-9]{3}$")] string Reference);

SignUp.Constraints.Validate(new SignUp("Ada", 12, "ABC-123"));   // AgeRange, Member = "Age"
```

A companion class picks them up too, even with no rule of its own: `[Constraints<Order>] public static partial class OrderRules;` generates `OrderRules.All` (and `OrderRules.Instance`, `OrderRules.Actions`) from the
annotations on `Order`, plus any `Constraint<Order>` field you add. A plain `[Constraints]` companion that already declares `Constraint<Order>` fields gets them as well. A member about a different type is an error (NECG007).

Names are the kebab-case of `<Property><Attribute>` (`name-required`, `age-range`, `reference-pattern`); if that collides with a constraint you declared, yours keeps the name and the annotation's gets an `Annotation` suffix.
Each attribute means what DataAnnotations says it means: null passes everything except `[Required]`, an empty string passes `[RegularExpression]`, and a pattern must match the whole string.
The generated code is plain C# with no `Validator` call and no reflection, so it is trim and AOT safe. `[ConstraintIgnore]` on a property leaves its annotations out. Any other validation
attribute (a custom one) is reported as the warning `NECG010`, not skipped silently; write those as a `Constraint<T>`, or mark the property `[ConstraintIgnore]`. `ErrorMessage` keeps its `{0}` (the `[Display(Name)]`), `{1}` and `{2}`. Cross-field rules, collections and
sequential rules still need constraints: annotations cover one property at a time. The generator in `Nullean.Entities.CsCheck` reads the same attributes and draws each rule's boundary: see [DataAnnotations](https://entities.nullean.net/integration/data-annotations/).

### Members that must be set are required too

A non-nullable reference property that has to be set also gets a null-only rule `<Property>Required` (`title-required`), with the property as `Violation.Member`, when it is declared
`required` or is a get-only auto property (`{ get; }` with no initializer or expression body, so only a constructor can set it). A value type, a `Nullable<T>` and a `T?` reference get none
(`required string?` may be null). An empty string passes the implicit rule; an explicit `[Required]` keeps DataAnnotations' meaning (null or blank fails) and is the only rule emitted for that
property. `[ConstraintIgnore]` on the property leaves it out, and `[Constraints<Order>(ImplicitRequired = false)]` (or `[Constraints(ImplicitRequired = false)]`) turns the implicit rules off for the
set. Positional record parameters are public init properties, not get-only, so they get no implicit rule: annotate them with `[Required]`. This is a change for a type that already used
`required` or get-only members under `[Constraints]` / `[Constraints<T>]`: its generated set now contains these extra rules.

### Constraints inside DataAnnotations validation

`[Constraints(ValidatableObject = true)]` (off by default) makes the type implement `IValidatableObject`, so whatever runs DataAnnotations validation runs its constraints too:
`Validator.TryValidateObject(..., validateAllProperties: true)`, minimal API `builder.Services.AddValidation()`, MVC model binding, Blazor's `DataAnnotationsValidator`, Options
`ValidateDataAnnotations()`. The generated `Validate` returns every error of `T.Constraints.Validate(this)` as a `ValidationResult` keyed by `Violation.Member`, except the rules generated
from the attributes (the validator checks those itself, and would otherwise report them twice). Implicit `<property>-required` rules are included, warnings and hints are not. Those
validators call `Validate` only once every attribute passes. `AddValidation()` cannot see a generated interface, so a type with no validation attribute must list `: IValidatableObject`
itself (the generator supplies the method). A type that already has a `Validate` is the error `NECG011`; a companion set is `NECG012`. See
[DataAnnotations](https://entities.nullean.net/integration/data-annotations/#constraints-inside-dataannotations-validation).

## Rules over collections and graphs

Most of the rules a real domain has are about *several* things at once: two items with one id, a reference to something that is not there, an include that loops.
Four shapes cover them, each reporting every offender with the offending value as `Evidence`, and none of them throws on bad data (a duplicate id
does not break the cycle check):

```csharp
Constraints<Site>.Unique(s => s.Pages, p => p.Url);                                        // no two pages at one URL
Constraints<Site>.References<Mount, string>(s => s.Mounts, m => [m.TocId], s => s.Tocs.Select(t => t.Id));   // every mount names a toc that exists
Constraints<Site>.Acyclic(s => s.Tocs, t => t.Id, t => t.IncludedIds);                      // "a -> b -> a" is the evidence
Constraints<Site>.NoChains(s => s.Redirects, r => r.From, r => r.To);                       // A to B while B goes to C
```

### The rest of the vocabulary

Rules that real configuration models keep needing, each reporting what is wrong in words that name the offender:

```csharp
Constraints<Docset>.Each(d => d.Pages, p => p.Title != "", p => $"page '{p.Path}' has no title");    // a message per item
Constraints<Docset>.Each(d => d.Redirects, r => r.To is null ? null : Problem(r));                   // or return the reason, null when fine
Constraints<Config>.OneOf(c => c.Environment, ["dev", "edge", "staging", "prod"]);                   // "'local' is not one of dev, edge, staging, prod."
Constraints<Config>.EachOneOf(c => c.Flags, c => c.KnownFlags);                                      // every value, allowed set from the value itself
Constraints<Docset>.CountBetween(d => d.Products, min: 1, max: 5);                                   // "Products has 0 items, expected between 1 and 5."
Constraints<Redirect>.AtMostOne(("to", r => r.To is not null), ("many", r => r.Many is not null));   // two ways of saying one thing
Constraints<Redirect>.ExactlyOne(...);  Constraints<Login>.AllOrNone(("user", ...), ("password", ...));
Constraints<Range>.InOrder(r => r.From, r => r.To, comparer: versionComparer);                       // an open (null) bound is not out of order
Constraints<Versions>.Sorted(v => v.Entries, e => e.Version, strict: true);
Constraints<Navigation>.NoPrefixes(n => n.Mounts, m => m.Path, PrefixMatch.Text);                    // "reference/apm" is a prefix of "reference/apm-agents"
```

`Unique`, `References`, `NoChains` and `KeysMatch` take `describe:` (a function from the offending item or key to the message) when the fixed `message:` is not enough, and `Unique` takes a
comparer (`StringComparer.OrdinalIgnoreCase`) for keys that differ only in case. `Always(select, predicate, member: "Versions")` names the member of a computed value, which the text of the selector cannot.
`Files<T>.DirectoriesExist` (Nullean.Entities.FileSystem) is the directory counterpart of `Exist`.

A rule that is a warning today and should be an error later, without editing it twice: `rule.WithSeverityUntil(Severity.Warning, until: date, after: Severity.Error)` reads the clock from the
`TimeProvider` the set is checked with. A *profile* over a shared set never touches the shared rules: `set.WithSeverity("rule-id", Severity.Hint)`, `set.WithSeverities(...)`, `set.Strict()` (every warning an error)
and `set.Without("rule-id")` each return a new set; a name that is not in the set throws, so a rename cannot silently turn a suppression into nothing.

## Reporting violations

A violation carries the rule (`ConstraintId`), a message, the `Evidence`, and, for the selector form of `Always`, the **member** it is about:
`Constraints<Customer>.Always(c => c.Email, e => e.Contains('@'))` reports `Member = "Email"` (read from the selector's text, so there is no expression tree and
it stays trim and AOT safe). That is what a validation response is keyed by. `ApplyOrThrow` and `Result.Unwrap` throw a `ConstraintViolationException` whose
`Violations` are the list itself, not the messages joined into one string. [ASP.NET Core](https://entities.nullean.net/integration/aspnetcore/)
shows the `ValidationProblem` mapping.

A rule that two sets name differently keeps each name: `ConstraintSet.From` copies a rule that is already named. `Describe("...")` adds prose.

## Entities that mutate in place

`Apply` is built for values that are replaced (records). A class that is changed in place (an EF Core entity, a classic aggregate) has no "before" to compare to:
when the mutation returns the very same object of a type without value equality, `Apply` does not call it a no-op; it runs the point-in-time constraints on the result.
For the sequential rules (`Transitions`, `Monotonic`, `Conserves`) keep a snapshot and use `Check`:

```csharp
var before = Snapshot(order);          // a copy, or the ORM's original values
order.Ship();
var violations = constraints.Check(before, order);
```

For EF Core, [Nullean.Entities.EntityFrameworkCore](https://www.nuget.org/packages/Nullean.Entities.EntityFrameworkCore) does this on `SaveChanges`, with EF's original values as the before.

## Trim and AOT

`Nullean.Entities` and `Nullean.Entities.Reactive` build with the trim and AOT analyzers on (`IsAotCompatible`), and `./build.sh aot` publishes a small app that uses the generated
constraints, `Apply`, a declared machine with its Mermaid round trip, temporal rules, `TemporalMonitor` and a Reactive constraint set as **NativeAOT**, and runs it.
The `Nullean.Entities.CsCheck` packages are not AOT-compatible: generated data is built by reflection, which is fine in tests.

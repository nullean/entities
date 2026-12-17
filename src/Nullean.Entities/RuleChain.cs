// A whole set of rules written as one chain: Constraints<T>.Define.Must(...).Unique(...).Monotonic(...). Each method calls the Constraints<T> factory of the
// same name, so a chained rule is the same rule a field would declare. The chain only adds the id, derived from what the rule says (see ConstraintName).

using System.Runtime.CompilerServices;

namespace Nullean.Entities;

#pragma warning disable CA1000
public static partial class Constraints<T>
{
	/// <summary>
	/// Starts a chain that declares a set of rules: <c>Constraints&lt;Board&gt;.Define.Must(...).Unique(...)</c>. Assign it to a <see cref="ConstraintSet{T}"/>.
	/// </summary>
	public static ConstraintChain<T> Define => new([]);
}
#pragma warning restore CA1000

// One rule of a chain, kept as a way to build it: every set built from a chain gets its own instances, so naming one never renames another's.
internal readonly record struct ChainLink<T>(string Kind, Func<Constraint<T>>? Build, Func<Constraint<T>, Constraint<T>>? Configure, SetUse? Use = null);

/// <summary>
/// The rules declared so far. Immutable: every method returns a new chain. Converts to <see cref="ConstraintSet{T}"/>, which builds the rules,
/// names each one from what it says and throws when a rule has no name or two rules share one.
/// </summary>
public class ConstraintChain<T>
{
	internal readonly IReadOnlyList<ChainLink<T>> Links;

	internal ConstraintChain(IReadOnlyList<ChainLink<T>> links) => Links = links;

	private ConfigurableConstraintChain<T> Append(string kind, string? id, Func<Constraint<T>> factory) =>
		new([.. Links, new ChainLink<T>(kind, () => id is null ? factory() : factory().Named(id), null)]);

	/// <summary>True in every state: <see cref="Constraints{T}.Always(Func{T, bool}, string)"/>. The id comes from <paramref name="message"/>.</summary>
	public ConfigurableConstraintChain<T> Must(Func<T, bool> predicate, string message) =>
		Append(nameof(Must), ConstraintName.FromMessage(message), () => Constraints<T>.Always(predicate, message));

	/// <summary>True of one member in every state, reported against that member. The id comes from <paramref name="message"/>.</summary>
	public ConfigurableConstraintChain<T> Must<TValue>(
		Func<T, TValue> select,
		Func<TValue, bool> predicate,
		string message,
		[CallerArgumentExpression(nameof(select))] string? selectExpression = null
	) => Append(nameof(Must), ConstraintName.FromMessage(message), () => Constraints<T>.Always(select, predicate, message, selectExpression: selectExpression));

	/// <summary>Starts a conditional rule: <c>When(guard).Must(requirement, message)</c>.</summary>
	public WhenChain<T> When(Func<T, bool> guard) => new(this, guard);

	internal ConfigurableConstraintChain<T> Conditional(Func<T, bool> guard, Func<T, bool> requirement, string message) =>
		Append(nameof(When), ConstraintName.FromMessage(message), () => Constraints<T>.When(guard).Requires(requirement, message));

	/// <summary>True of every item, one violation per item that is not: <see cref="Constraints{T}.Each{TItem}(Func{T, IEnumerable{TItem}}, Func{TItem, bool}, Func{TItem, string}, Func{TItem, SourceLocation}, string)"/>.</summary>
	public ConfigurableConstraintChain<T> Each<TItem>(
		Func<T, IEnumerable<TItem>> items,
		Func<TItem, bool> predicate,
		string message,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null
	) => Append(nameof(Each), ConstraintName.FromMessage(message), () => Constraints<T>.Each(items, predicate, _ => message, itemsExpression: itemsExpression));

	/// <summary>
	/// True of every item, one violation per item that is not, with a message built from the failing item and, optionally, the line it came from
	/// (<see cref="Constraints{T}.Each{TItem}(Func{T, IEnumerable{TItem}}, Func{TItem, bool}, Func{TItem, string}, Func{TItem, SourceLocation}, string)"/>).
	/// The id is <c>&lt;items&gt;-each</c>: a message built at run time has no text to name the rule from.
	/// </summary>
	public ConfigurableConstraintChain<T> Each<TItem>(
		Func<T, IEnumerable<TItem>> items,
		Func<TItem, bool> predicate,
		Func<TItem, string> message,
		Func<TItem, SourceLocation?>? at = null,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null
	) => Append(nameof(Each), ConstraintName.Each(itemsExpression), () => Constraints<T>.Each(items, predicate, message, at, itemsExpression));

	/// <summary>
	/// A rule that yields its own violations, of any severity and with any evidence (<see cref="Constraints{T}.Check"/>). Nothing in it says what to call the rule:
	/// name it with <c>.Configure(rule =&gt; rule.Named("..."))</c>.
	/// </summary>
	public ConfigurableConstraintChain<T> Check(Func<T, IEnumerable<Violation>> check) => Append(nameof(Check), null, () => Constraints<T>.Check(check));

	/// <summary>
	/// <paramref name="check"/> runs on every item and returns its violations, of any severity (<see cref="Constraints{T}.EachCheck{TItem}"/>). The id is <c>&lt;items&gt;-each-check</c>.
	/// </summary>
	public ConfigurableConstraintChain<T> EachCheck<TItem>(
		Func<T, IEnumerable<TItem>> items,
		Func<T, TItem, IEnumerable<Violation>> check,
		Func<TItem, SourceLocation?>? at = null,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null
	) => Append(nameof(EachCheck), ConstraintName.EachCheck(itemsExpression), () => Constraints<T>.EachCheck(items, check, at, itemsExpression));

	/// <summary>
	/// No two items share a key. The id is <c>&lt;items&gt;-unique-&lt;key&gt;</c>. <paramref name="comparer"/> says when two keys are one, <paramref name="at"/> points a violation
	/// at the duplicate's line, and <paramref name="describe"/> (the key and how many items have it) or <paramref name="describeGroup"/> (the key and the items) write the message per key.
	/// </summary>
	public ConfigurableConstraintChain<T> Unique<TItem, TKey>(
		Func<T, IEnumerable<TItem>> items,
		Func<TItem, TKey> key,
		string? message = null,
		IEqualityComparer<TKey>? comparer = null,
		Func<TItem, SourceLocation?>? at = null,
		Func<TKey, int, string>? describe = null,
		Func<TKey, IReadOnlyList<TItem>, string>? describeGroup = null,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null,
		[CallerArgumentExpression(nameof(key))] string? keyExpression = null
	) =>
		Append(
			nameof(Unique),
			ConstraintName.Unique(itemsExpression, keyExpression),
			() => Constraints<T>.Unique(items, key, comparer, message, at, describe, describeGroup, itemsExpression)
		);

	/// <summary>A value only moves one way. The id is <c>&lt;value&gt;-never-decreases</c> or <c>-never-increases</c>.</summary>
	public ConfigurableConstraintChain<T> Monotonic<TValue>(
		Func<T, TValue> selector,
		MonotonicDirection direction,
		string? message = null,
		[CallerArgumentExpression(nameof(selector))] string? selectorExpression = null
	) =>
		Append(
			nameof(Monotonic),
			ConstraintName.Monotonic(selectorExpression, direction == MonotonicDirection.NonDecreasing),
			() => Constraints<T>.Monotonic(selector, direction, message)
		);

	/// <summary>
	/// The value of each item only moves one way across a change, items matched by key (<see cref="Constraints{T}.MonotonicPerKey{TItem, TKey, TValue}"/>). Items that are new or gone are not
	/// compared. The id is <c>&lt;items&gt;-&lt;value&gt;-never-decreases</c> or <c>-never-increases</c>.
	/// </summary>
	public ConfigurableConstraintChain<T> MonotonicPerKey<TItem, TKey, TValue>(
		Func<T, IEnumerable<TItem>> items,
		Func<TItem, TKey> key,
		Func<TItem, TValue> value,
		MonotonicDirection direction,
		string? message = null,
		Func<TKey, TValue, TValue, string>? describe = null,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null,
		[CallerArgumentExpression(nameof(value))] string? valueExpression = null
	) where TKey : notnull =>
		Append(
			nameof(MonotonicPerKey),
			ConstraintName.MonotonicPerKey(itemsExpression, valueExpression, direction == MonotonicDirection.NonDecreasing),
			() => Constraints<T>.MonotonicPerKey(items, key, value, direction, message, describe, itemsExpression)
		);

	/// <summary>Doing it twice is doing it once. The id is <c>&lt;action&gt;-idempotent</c>.</summary>
	public ConfigurableConstraintChain<T> Idempotent(
		Func<T, T> action,
		string? message = null,
		[CallerArgumentExpression(nameof(action))] string? actionExpression = null
	) => Append(nameof(Idempotent), ConstraintName.Idempotent(actionExpression), () => Constraints<T>.Idempotent(action, message));

	/// <summary>A step neither creates nor destroys a quantity. The id is <c>&lt;value&gt;-conserved</c>.</summary>
	public ConfigurableConstraintChain<T> Conserves<TValue>(
		Func<T, TValue> selector,
		string? message = null,
		[CallerArgumentExpression(nameof(selector))] string? selectorExpression = null
	) => Append(nameof(Conserves), ConstraintName.Conserves(selectorExpression), () => Constraints<T>.Conserves(selector, message));

	/// <summary>The order items are listed in does not change the result. The id is <c>&lt;result&gt;-ignores-order-of-&lt;items&gt;</c>.</summary>
	public ConfigurableConstraintChain<T> OrderIndependent<TItem, TResult>(
		Func<T, IReadOnlyList<TItem>> items,
		Func<T, IReadOnlyList<TItem>, T> withItems,
		Func<T, TResult> result,
		IEqualityComparer<TResult>? comparer = null,
		string? message = null,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null,
		[CallerArgumentExpression(nameof(result))] string? resultExpression = null
	) =>
		Append(
			nameof(OrderIndependent),
			ConstraintName.OrderIndependent(itemsExpression, resultExpression),
			() => Constraints<T>.OrderIndependent(items, withItems, result, comparer, message)
		);

	/// <summary>Starts the legal moves of a state: <c>Transitions(select).Allow(a, b).Allow(b, c)</c>. The id is <c>&lt;state&gt;-transitions</c>.</summary>
	public TransitionStart<T, TState> Transitions<TState>(
		Func<T, TState> selector,
		[CallerArgumentExpression(nameof(selector))] string? selectorExpression = null
	) => new(this, selector, ConstraintName.Transitions(selectorExpression));

	internal ConfigurableConstraintChain<T> Moves<TState>(Func<T, TState> selector, string? id, (TState From, TState To)[] allowed) =>
		Append(nameof(Transitions), id, () =>
		{
			var builder = Constraints<T>.Transitions(selector);
			foreach (var (from, to) in allowed)
			{
				_ = builder.Allow(from, to);
			}
			return builder;
		});

	/// <summary>
	/// Runs another set on a member (<see cref="Constraints{T}.Nested{TItem}(Func{T, TItem}, ConstraintSet{TItem}, string)"/>). Only needed to choose the set:
	/// a <c>[Constraints]</c> type already runs the member type's own set, and naming the member here replaces that. The id is the member's name.
	/// </summary>
	public ConfigurableConstraintChain<T> Nested<TItem>(
		Func<T, TItem?> select,
		ConstraintSet<TItem> rules,
		[CallerArgumentExpression(nameof(select))] string? selectExpression = null
	) => Append(nameof(Nested), ConstraintName.FromLambda(selectExpression), () => Constraints<T>.Nested(select, rules, selectExpression));

	/// <summary>The same for a member that is a nullable value type.</summary>
	public ConfigurableConstraintChain<T> Nested<TItem>(
		Func<T, TItem?> select,
		ConstraintSet<TItem> rules,
		[CallerArgumentExpression(nameof(select))] string? selectExpression = null
	) where TItem : struct => Append(nameof(Nested), ConstraintName.FromLambda(selectExpression), () => Constraints<T>.Nested(select, rules, selectExpression));

	/// <summary>The same, on every item.</summary>
	public ConfigurableConstraintChain<T> Nested<TItem>(
		Func<T, IEnumerable<TItem>?> items,
		ConstraintSet<TItem> rules,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null
	) => Append(nameof(Nested), ConstraintName.FromLambda(itemsExpression), () => Constraints<T>.Nested(items, rules, itemsExpression));

	/// <summary>The same, on every value of a dictionary.</summary>
	public ConfigurableConstraintChain<T> Nested<TKey, TItem>(
		Func<T, IEnumerable<KeyValuePair<TKey, TItem>>?> entries,
		ConstraintSet<TItem> rules,
		[CallerArgumentExpression(nameof(entries))] string? entriesExpression = null
	) => Append(nameof(Nested), ConstraintName.FromLambda(entriesExpression), () => Constraints<T>.Nested(entries, rules, entriesExpression));

	/// <summary>
	/// Checks a <typeparamref name="TItem"/> with <paramref name="rules"/> instead of the type's own set, wherever the nested rules reach one. A
	/// <c>Nested</c> rule, which names a set for one member, keeps its own. When a set further in also has a <c>Use</c> for the type, the outer one wins.
	/// This is not a rule: it adds nothing to the set's rules and <c>Configure</c> is not offered after it.
	/// Deeper down, only a type with a set attached to it has a nested rule for this to replace.
	/// </summary>
	public ConstraintChain<T> Use<TItem>(ConstraintSet<TItem> rules)
	{
		ArgumentNullException.ThrowIfNull(rules);
		return new([.. Links, new ChainLink<T>(nameof(Use), null, null, new SetUse(typeof(TItem), rules))]);
	}

	/// <summary>
	/// A rule any other factory built (<c>Add(Constraints&lt;Board&gt;.Acyclic(...), "no-cycles")</c>). The set gets its own copy, so <c>Configure</c> does not
	/// change <paramref name="rule"/>. <paramref name="name"/> may be left out for a rule that already has one.
	/// </summary>
	public ConfigurableConstraintChain<T> Add(Constraint<T> rule, string? name = null)
	{
		ArgumentNullException.ThrowIfNull(rule);
		return Append(nameof(Add), null, () =>
		{
			// The default messages of a factory's rule read the name of the instance it built, so an unnamed one is named before it is copied.
			if (name is not null && rule.Name is null)
			{
				_ = rule.Named(name);
			}
			var copy = rule.Copy();
			return name is null ? copy : copy.Named(name);
		});
	}

	/// <summary>Builds the set. Each call builds the rules fresh.</summary>
	public ConstraintSet<T> ToSet()
	{
		var rules = new List<Constraint<T>>(Links.Count);
		var names = new HashSet<string>(StringComparer.Ordinal);
		var uses = new List<SetUse>();
		foreach (var link in Links)
		{
			if (link.Use is { } use)
			{
				if (uses.Any(u => u.About == use.About))
				{
					throw new InvalidOperationException($"Use names {use.About.Name} twice.");
				}
				uses.Add(use);
				continue;
			}
			var rule = link.Build!();
			rule = link.Configure?.Invoke(rule) ?? rule;
			var position = rules.Count + 1;
			if (rule.Name is not { } name)
			{
				throw new InvalidOperationException(
					$"Rule {position} ({link.Kind}) has no id: none can be read from what it declares. Add .Configure(rule => rule.Named(\"...\"))."
				);
			}
			if (!names.Add(name))
			{
				throw new InvalidOperationException(
					$"Rule {position} ({link.Kind}) has the id '{name}', which an earlier rule already has. Add .Configure(rule => rule.Named(\"...\"))."
				);
			}
			rules.Add(rule);
		}
		return new ConstraintSet<T>(rules, uses);
	}

#pragma warning disable CA2225 // ToSet is the named alternative
	public static implicit operator ConstraintSet<T>(ConstraintChain<T> chain)
	{
		ArgumentNullException.ThrowIfNull(chain);
		return chain.ToSet();
	}
#pragma warning restore CA2225
}

/// <summary>A chain that ends in a rule, which <see cref="Configure"/> can change.</summary>
public class ConfigurableConstraintChain<T> : ConstraintChain<T>
{
	internal ConfigurableConstraintChain(IReadOnlyList<ChainLink<T>> links) : base(links)
	{ }

	/// <summary>Changes the rule just before, and only that one: <c>.Configure(rule =&gt; rule.Named("ids").WithSeverity(Severity.Warning))</c>.</summary>
	public ConfigurableConstraintChain<T> Configure(Func<Constraint<T>, Constraint<T>> configure)
	{
		ArgumentNullException.ThrowIfNull(configure);
		var last = Links[^1];
		var earlier = last.Configure;
		var combined = earlier is null ? configure : rule => configure(earlier(rule));
		return new([.. Links.Take(Links.Count - 1), last with { Configure = combined }]);
	}
}

/// <summary>Built by <see cref="ConstraintChain{T}.When"/>.</summary>
public sealed class WhenChain<T>
{
	private readonly ConstraintChain<T> _chain;
	private readonly Func<T, bool> _guard;

	internal WhenChain(ConstraintChain<T> chain, Func<T, bool> guard) => (_chain, _guard) = (chain, guard);

	/// <summary>Violated when the guard holds and <paramref name="requirement"/> does not. The id comes from <paramref name="message"/>.</summary>
	public ConfigurableConstraintChain<T> Must(Func<T, bool> requirement, string message) => _chain.Conditional(_guard, requirement, message);
}

/// <summary>Built by <see cref="ConstraintChain{T}.Transitions{TState}"/>; needs at least one <see cref="Allow"/>.</summary>
public sealed class TransitionStart<T, TState>
{
	private readonly ConstraintChain<T> _chain;
	private readonly Func<T, TState> _selector;
	private readonly string? _id;

	internal TransitionStart(ConstraintChain<T> chain, Func<T, TState> selector, string? id) => (_chain, _selector, _id) = (chain, selector, id);

	/// <summary>Adds the first legal move.</summary>
	public TransitionChain<T, TState> Allow(TState from, TState to) => new(_chain, _selector, _id, [(from, to)]);
}

/// <summary>Built by <see cref="TransitionStart{T, TState}.Allow"/>: more legal moves of the same rule, or the next rule of the chain.</summary>
public sealed class TransitionChain<T, TState> : ConfigurableConstraintChain<T>
{
	private readonly ConstraintChain<T> _before;
	private readonly Func<T, TState> _selector;
	private readonly string? _id;
	private readonly (TState From, TState To)[] _allowed;

	internal TransitionChain(ConstraintChain<T> before, Func<T, TState> selector, string? id, (TState From, TState To)[] allowed) : base(
			before.Moves(selector, id, allowed).Links
		) => (_before, _selector, _id, _allowed) = (before, selector, id, allowed);

	/// <summary>Adds another legal move.</summary>
	public TransitionChain<T, TState> Allow(TState from, TState to) => new(_before, _selector, _id, [.. _allowed, (from, to)]);
}

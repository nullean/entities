// Rules over a member that has a rule set of its own: run that set on the member, and say where in the whole value each violation is.

using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Nullean.Entities;

#pragma warning disable CA1000
public static partial class Constraints<T>
{
	/// <summary>
	/// Runs <paramref name="rules"/> on the value <paramref name="select"/> picks out; a null is not checked. A violation keeps its message and severity, its
	/// member becomes the path from the whole value (<c>Owner.Name</c>) and the nested rule's id is its <see cref="Violation.NestedConstraintId"/>. Rules about a
	/// change are not run: there is no "before" for a member. <c>[Constraints]</c> types get this for every member whose type has a set of its own.
	/// </summary>
	public static Constraint<T> Nested<TItem>(
		Func<T, TItem?> select,
		ConstraintSet<TItem> rules,
		[CallerArgumentExpression(nameof(select))] string? selectExpression = null
	)
	{
		ArgumentNullException.ThrowIfNull(rules);
		return Nested(select, () => rules, selectExpression);
	}

	/// <inheritdoc cref="Nested{TItem}(Func{T, TItem}, ConstraintSet{TItem}, string)"/>
	[EditorBrowsable(EditorBrowsableState.Advanced)]
	public static Constraint<T> Nested<TItem>(
		Func<T, TItem?> select,
		Func<ConstraintSet<TItem>> rules,
		[CallerArgumentExpression(nameof(select))] string? selectExpression = null
	)
	{
		var member = MemberOf(selectExpression);
		return NestedRule(value => select(value) is { } item ? [(member, item)] : [], rules);
	}

	/// <summary>The same for a member that is a nullable value type.</summary>
	public static Constraint<T> Nested<TItem>(
		Func<T, TItem?> select,
		ConstraintSet<TItem> rules,
		[CallerArgumentExpression(nameof(select))] string? selectExpression = null
	) where TItem : struct
	{
		ArgumentNullException.ThrowIfNull(rules);
		return Nested(select, () => rules, selectExpression);
	}

	/// <summary>The same for a member that is a nullable value type.</summary>
	[EditorBrowsable(EditorBrowsableState.Advanced)]
	public static Constraint<T> Nested<TItem>(
		Func<T, TItem?> select,
		Func<ConstraintSet<TItem>> rules,
		[CallerArgumentExpression(nameof(select))] string? selectExpression = null
	) where TItem : struct
	{
		var member = MemberOf(selectExpression);
		return NestedRule<TItem>(value => select(value) is { } item ? [(member, item)] : [], rules);
	}

	/// <summary>Runs <paramref name="rules"/> on every item; the member of a violation is <c>Items[2].Title</c>.</summary>
	public static Constraint<T> Nested<TItem>(
		Func<T, IEnumerable<TItem>?> items,
		ConstraintSet<TItem> rules,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null
	)
	{
		ArgumentNullException.ThrowIfNull(rules);
		return Nested(items, () => rules, itemsExpression);
	}

	/// <inheritdoc cref="Nested{TItem}(Func{T, IEnumerable{TItem}}, ConstraintSet{TItem}, string)"/>
	[EditorBrowsable(EditorBrowsableState.Advanced)]
	public static Constraint<T> Nested<TItem>(
		Func<T, IEnumerable<TItem>?> items,
		Func<ConstraintSet<TItem>> rules,
		[CallerArgumentExpression(nameof(items))] string? itemsExpression = null
	)
	{
		var member = MemberOf(itemsExpression);
		return NestedRule(value => (items(value) ?? []).Select((item, i) => ((string?)$"{member}[{i}]", item)), rules);
	}

	/// <summary>Runs <paramref name="rules"/> on every value of a dictionary; the member of a violation is <c>Products[apm].Name</c>.</summary>
	public static Constraint<T> Nested<TKey, TItem>(
		Func<T, IEnumerable<KeyValuePair<TKey, TItem>>?> entries,
		ConstraintSet<TItem> rules,
		[CallerArgumentExpression(nameof(entries))] string? entriesExpression = null
	)
	{
		ArgumentNullException.ThrowIfNull(rules);
		return Nested(entries, () => rules, entriesExpression);
	}

	/// <inheritdoc cref="Nested{TKey, TItem}(Func{T, IEnumerable{KeyValuePair{TKey, TItem}}}, ConstraintSet{TItem}, string)"/>
	[EditorBrowsable(EditorBrowsableState.Advanced)]
	public static Constraint<T> Nested<TKey, TItem>(
		Func<T, IEnumerable<KeyValuePair<TKey, TItem>>?> entries,
		Func<ConstraintSet<TItem>> rules,
		[CallerArgumentExpression(nameof(entries))] string? entriesExpression = null
	)
	{
		var member = MemberOf(entriesExpression);
		return NestedRule(value => (entries(value) ?? []).Select(e => ((string?)$"{member}[{e.Key}]", e.Value)), rules);
	}

	// rules is asked for when the check runs, not when the rule is built: a type that holds itself (a tree) reads its own set while that set is being made.
	private static Constraint<T> NestedRule<TItem>(Func<T, IEnumerable<(string? At, TItem Item)>> children, Func<ConstraintSet<TItem>> rules)
	{
		Constraint<T> self = null!;
		return self = new(
			ConstraintKind.PointInTime,
			(_, next, time) =>
				[
					.. children(next).SelectMany(
						child => NestedValidation.Of(child.Item, rules, time, self.IsReplaceableByUse).Select(
							v =>
								v with
								{
									NestedConstraintId = v.NestedConstraintId is { } deeper ? $"{v.ConstraintId}.{deeper}" : v.ConstraintId,
									Member = (child.At, v.Member) switch
									{
										(null, var inner) => inner,
										(var at, null) => at,
										var (at, inner) => $"{at}.{inner}",
									},
								}
						)
					),
				],
			nameof(Nested)
		);
	}
}
#pragma warning restore CA1000

// A value that holds itself (a child with a reference to its parent) would be validated forever: a value already being validated on this thread is not
// validated again inside itself.
internal static class NestedValidation
{
	[ThreadStatic]
	private static HashSet<object>? InProgress;

	public static IReadOnlyList<Violation> Of<TItem>(TItem item, Func<ConstraintSet<TItem>> rules, TimeProvider time, bool replaceable)
	{
		if (replaceable && SetUses.For<TItem>() is { } used)
		{
			rules = () => used;
		}
		if (item is null)
		{
			return [];
		}
		if (typeof(TItem).IsValueType)
		{
			return rules().Validate(item, time);
		}
		// The comparer is the point: two equal records are still two values.
#pragma warning disable IDE0028
		var seen = InProgress ??= new(ReferenceEqualityComparer.Instance);
#pragma warning restore IDE0028
		if (!seen.Add(item))
		{
			return [];
		}
		try
		{
			return rules().Validate(item, time);
		}
		finally
		{
			_ = seen.Remove(item);
		}
	}
}

// A Use<TItem>(set) of the set being validated: the type it is about and the set to run instead of that type's own.
internal readonly record struct SetUse(Type About, object Rules);

// The Use choices in force while a rule runs. Validation is synchronous, so they are held per thread. The first to name a type wins: that is the outermost
// set, the one being validated.
internal static class SetUses
{
	[ThreadStatic]
	private static Dictionary<Type, object>? InForce;

	public static ConstraintSet<TItem>? For<TItem>() =>
		InForce is { } used && used.TryGetValue(typeof(TItem), out var rules) ? (ConstraintSet<TItem>)rules : null;

	public static List<Type> Enter(IReadOnlyList<SetUse> uses)
	{
		var inForce = InForce ??= [];
		var added = new List<Type>(uses.Count);
		foreach (var use in uses)
		{
			if (inForce.TryAdd(use.About, use.Rules))
			{
				added.Add(use.About);
			}
		}
		return added;
	}

	public static void Leave(List<Type> added)
	{
		foreach (var about in added)
		{
			_ = InForce!.Remove(about);
		}
	}
}

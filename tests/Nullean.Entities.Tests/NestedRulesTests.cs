// A member whose type has a rule set of its own is checked with it: by the generator unless the class opts out, or by a Nested rule that names a set.

using AwesomeAssertions;

namespace Nullean.Entities.Tests;

[Constraints]
internal sealed partial record Tag(string Name)
{
	public static readonly Constraint<Tag> Named = Constraints<Tag>.Always(t => t.Name.Length > 0, "A tag has a name.");
}

internal sealed record Card(int Id, string Title);

[Constraints<Card>]
internal static partial class CardRules
{
	public static readonly Constraint<Card> Titled = Constraints<Card>.Always(c => c.Title, t => t.Length > 0, "A card has a title.");
}

internal sealed record Owner(string Name);

internal static class OwnerSets
{
	// not attached to Owner: only a rule that names it runs it
	public static readonly ConstraintSet<Owner> Strict = ConstraintSet.From(
		("owner-named", Constraints<Owner>.Always(o => o.Name.Length > 0, "An owner has a name."))
	);
}

[Constraints]
internal readonly partial record struct Points(int Value)
{
	public static readonly Constraint<Points> NotNegative = Constraints<Points>.Always(p => p.Value >= 0, "Points are not negative.");
}

// no rule of its own: it has a set because its members' types do
[Constraints]
internal sealed partial record Lane(IReadOnlyList<Card> Cards, Tag? Tag, IReadOnlyDictionary<string, Tag> Labels, Points Points, Points? Bonus);

[Constraints]
internal sealed partial record Wall(IReadOnlyList<Lane> Lanes);

[Constraints(ValidateNested = false)]
internal sealed partial record Drawer(Tag Tag)
{
	public static readonly Constraint<Drawer> Present = Constraints<Drawer>.Always(d => d is not null, "A drawer.");
}

[Constraints]
internal sealed partial record Cabinet([property: ConstraintIgnore] Tag Ignored, Tag Checked);

internal sealed record Desk(Tag Tag, Owner Owner);

[Constraints<Desk>]
internal static partial class DeskRules
{
	public static readonly ConstraintSet<Desk> Rules = Constraints<Desk>
		.Define
		.Nested(d => d.Owner, OwnerSets.Strict)
		.Nested(d => d.Tag, ConstraintSet.From(("short", Constraints<Tag>.Always(t => t.Name.Length < 4, "A short name."))));
}

[Constraints]
internal sealed partial record Branch(string Name, List<Branch> Children)
{
	public static readonly Constraint<Branch> Named = Constraints<Branch>.Always(n => n.Name.Length > 0, "A node has a name.");
}

public class NestedRulesTests
{
	private static IEnumerable<(string Id, string? Member)> Found<T>(ConstraintSet<T> set, T value) =>
		set.Validate(value).Select(v => (v.NestedConstraintId is null ? v.ConstraintId! : $"{v.ConstraintId}.{v.NestedConstraintId}", v.Member));

	private static Lane BadLane() => new([new(1, "ok"), new(2, "")], new(""), new Dictionary<string, Tag> { ["a"] = new("") }, new(-1), new Points(-2));

	[Test]
	public void Members_are_checked_with_their_own_sets_and_say_where() =>
		Found(Lane.Constraints, BadLane())
			.Should()
			.BeEquivalentTo(new (string, string?)[]
			{
				("cards.titled", "Cards[1].Title"),
				("tag.named", "Tag"),
				("labels.named", "Labels[a]"),
				("points.not-negative", "Points"),
				("bonus.not-negative", "Bonus"),
			});

	[Test]
	public void A_null_member_is_not_checked() => Lane.Constraints.Validate(new([], null, new Dictionary<string, Tag>(), new(0), null)).Should().BeEmpty();

	[Test]
	public void Nesting_goes_as_deep_as_the_types_do()
	{
		Found(Wall.Constraints, new([new([new(1, "")], null, new Dictionary<string, Tag>(), new(0), null)]))
			.Should()
			.Equal(("lanes.cards.titled", "Lanes[0].Cards[0].Title"));
	}

	[Test]
	public void A_class_or_a_member_can_opt_out()
	{
		Drawer.Constraints.Validate(new(new(""))).Should().BeEmpty();
		Found(Cabinet.Constraints, new(new(""), new(""))).Should().Equal(("checked.named", "Checked"));
	}

	[Test]
	public void A_Nested_rule_names_another_set_and_replaces_the_types_own()
	{
		Found(DeskRules.All, new(new("long name"), new(""))).Should().Equal(("owner.owner-named", "Owner"), ("tag.short", "Tag"));
		DeskRules.All.Validate(new(new(""), new("o"))).Should().BeEmpty();
		DeskRules.Ids.Owner.Should().Be("owner");
	}

	[Test]
	public void A_value_that_holds_itself_is_checked_once()
	{
		var root = new Branch("", []);
		root.Children.Add(new Branch("", [root]));

		// the root, its child, and the root again as the child's child; there it stops
		Found(Branch.Constraints, root)
			.Should()
			.BeEquivalentTo(new (string, string?)[]
			{
				("named", null),
				("children.named", "Children[0]"),
				("children.children.named", "Children[0].Children[0]")
			});
	}

	[Test]
	public void The_report_finds_what_a_nested_rule_broke()
	{
		var rule = Constraints<Lane>.Nested(l => l.Cards, CardRules.All).Named("cards");
		var report = ConstraintSet.From(("cards", rule)).Report(BadLane());

		report.Of(rule).Select(v => (v.ConstraintId, v.NestedConstraintId)).Should().Equal(("cards", "titled"));
	}
}

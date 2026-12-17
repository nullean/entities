// The rule chain: each method is the factory of the same name, ids come from what a rule says, Configure changes one rule, and the generator
// (wired in on this project) treats a chained set as the rules of its class.

using AwesomeAssertions;

namespace Nullean.Entities.Tests;

internal enum BoardState
{
	Open,
	Archived,
}

internal sealed record BoardItem(int Id, string Title, bool Done);

internal sealed record Board(IReadOnlyList<BoardItem> Items, int Version, BoardState State = BoardState.Open)
{
	public int Total => Items.Count;

	public int FirstId => Items.Count == 0 ? 0 : Items[0].Id;

	public string Summary => string.Join(",", Items.Select(i => i.Title).Order(StringComparer.Ordinal));

	public Board ClearDone() => this with { Items = [.. Items.Where(i => !i.Done)], Version = Version + 1 };
}

[Constraints<Board>]
internal static partial class BoardConstraints
{
	public static readonly ConstraintSet<Board> Rules = Constraints<Board>
		.Define
		.Must(b => b.Items.All(i => i.Title.Length > 0), "Every title is valid.")
		.Unique(b => b.Items, i => i.Id)
		.Monotonic(b => b.Version, MonotonicDirection.NonDecreasing)
		.Idempotent(b => b.ClearDone())
		.OrderIndependent(b => b.Items, (b, items) => b with { Items = items }, b => b.Summary);

	// a field next to a chain stays a rule of the class
	public static readonly Constraint<Board> VersionIsNotNegative = Constraints<Board>.Always(b => b.Version >= 0, "negative version");

	// a set the author uses themselves is not a source of rules
	public static readonly ConstraintSet<Board> ArchiveStep = ConstraintSet.From(
		("archived", Constraints<Board>.Always(b => b.State == BoardState.Archived, "not archived"))
	);
}

// The rules that have no chain method of their own in the first place: per-item messages, a rule that yields violations, and the per-key and keyed shapes.
[Constraints<Board>]
internal static partial class BoardPerItemConstraints
{
	public static readonly ConstraintSet<Board> Rules = Constraints<Board>
		.Define
		.Each(b => b.Items, i => i.Title.Length > 0, i => $"item {i.Id} has no title", i => new SourceLocation("board.yml", i.Id))
		.EachCheck(b => b.Items, (_, i) => i.Done ? [Violation.Warning($"item {i.Id} is done")] : [])
		.Check(b => b.Version < 0 ? [Violation.Error("negative version")] : [])
		.Configure(r => r.Named("version-is-valid"))
		.MonotonicPerKey(b => b.Items, i => i.Title, i => i.Id, MonotonicDirection.NonDecreasing)
		.Unique(b => b.Items, i => i.Title, comparer: StringComparer.OrdinalIgnoreCase, describe: (key, count) => $"{count} items are called '{key}'");
}

public class RuleChainTests
{
	private static readonly Board Good = new([new(1, "a", false), new(2, "b", true)], 1);
	private static readonly Board Bad = new([new(1, "", false), new(1, "b", true)], 0, BoardState.Archived);

	// The chained rule and the factory's rule say the same thing about a passing and a failing pair.
	private static void SameAs(ConstraintSet<Board> chain, Constraint<Board> factory)
	{
		var chained = chain.AsConstraints().Single();
		chained.Kind.Should().Be(factory.Kind);
		chained.Shape.GetType().Should().Be(factory.Shape.GetType());
		chained.Shape.Factory.Should().Be(factory.Shape.Factory);
		(chained.Guard is null).Should().Be(factory.Guard is null);
		_ = factory.Named(chained.Name!);
		foreach (var (previous, next) in new[] { (Good, Good), (Good, Bad), (Bad, Good), (Bad, Bad) })
		{
			chained
				.Check(previous, next)
				.Select(v => (v.Message, v.Member, v.Severity))
				.Should()
				.Equal(factory.Check(previous, next).Select(v => (v.Message, v.Member, v.Severity)));
		}
	}

	[Test]
	public void Must_is_Always() =>
		SameAs(Constraints<Board>.Define.Must(b => b.Version > 0, "Versioned."), Constraints<Board>.Always(b => b.Version > 0, "Versioned."));

	[Test]
	public void Must_on_a_member_reports_the_member() =>
		SameAs(Constraints<Board>.Define.Must(b => b.Version, v => v > 0, "Versioned."), Constraints<Board>.Always(b => b.Version, v => v > 0, "Versioned."));

	[Test]
	public void When_Must_is_When_Requires() =>
		SameAs(
			Constraints<Board>.Define.When(b => b.State == BoardState.Archived).Must(b => b.Version > 0, "Archived boards are versioned."),
			Constraints<Board>.When(b => b.State == BoardState.Archived).Requires(b => b.Version > 0, "Archived boards are versioned.")
		);

	[Test]
	public void Each_is_Each() =>
		SameAs(
			Constraints<Board>.Define.Each(b => b.Items, i => i.Title.Length > 0, "Titled."),
			Constraints<Board>.Each(b => b.Items, i => i.Title.Length > 0, _ => "Titled.")
		);

	[Test]
	public void Each_with_a_message_from_the_item_is_Each() =>
		SameAs(
			Constraints<Board>.Define.Each(b => b.Items, i => i.Title.Length > 0, i => $"item {i.Id} has no title", i => new SourceLocation("board.yml", i.Id)),
			Constraints<Board>.Each(b => b.Items, i => i.Title.Length > 0, i => $"item {i.Id} has no title", i => new SourceLocation("board.yml", i.Id))
		);

	[Test]
	public void Each_with_a_message_from_the_item_names_the_item_and_the_line()
	{
		var violation = BoardPerItemConstraints.Rules.Validate(Bad).Single(v => v.ConstraintId == "items-each");

		violation.Message.Should().Be("item 1 has no title");
		violation.Member.Should().Be("Items");
		violation.Line.Should().Be(1);
		violation.Evidence.Should().Be(Bad.Items[0]);
	}

	[Test]
	public void Check_is_Check() =>
		SameAs(
			Constraints<Board>.Define.Check(b => b.Version < 1 ? [Violation.Error("small")] : []).Configure(r => r.Named("version-check")),
			Constraints<Board>.Check(b => b.Version < 1 ? [Violation.Error("small")] : [])
		);

	[Test]
	public void EachCheck_is_EachCheck() =>
		SameAs(
			Constraints<Board>.Define.EachCheck(b => b.Items, (_, i) => i.Done ? [Violation.Warning($"{i.Id} done")] : []),
			Constraints<Board>.EachCheck(b => b.Items, (_, i) => i.Done ? [Violation.Warning($"{i.Id} done")] : [])
		);

	[Test]
	public void MonotonicPerKey_is_MonotonicPerKey()
	{
		SameAs(
			Constraints<Board>.Define.MonotonicPerKey(b => b.Items, i => i.Title, i => i.Id, MonotonicDirection.NonDecreasing),
			Constraints<Board>.MonotonicPerKey(b => b.Items, i => i.Title, i => i.Id, MonotonicDirection.NonDecreasing)
		);

		var before = new Board([new(5, "a", false), new(1, "b", false)], 1);
		var after = new Board([new(4, "a", false), new(9, "b", false), new(0, "new", false)], 1);
		BoardPerItemConstraints
			.Rules
			.AsConstraints()
			.Single(c => c.Name == "items-id-never-decreases")
			.Check(before, after)
			.Should()
			.ContainSingle()
			.Which
			.Message
			.Should()
			.Contain("'a'");
	}

	[Test]
	public void Unique_with_a_comparer_and_a_description_is_Unique()
	{
		var twice = new Board([new(1, "A", false), new(2, "a", false)], 1);

		BoardPerItemConstraints.Rules.Validate(twice).Single(v => v.ConstraintId == "items-unique-title").Message.Should().Be("2 items are called 'A'");
		SameAs(
			Constraints<Board>.Define.Unique(b => b.Items, i => i.Id, "dup", at: i => new SourceLocation("f", i.Id)),
			Constraints<Board>.Unique(b => b.Items, i => i.Id, null, "dup", i => new SourceLocation("f", i.Id))
		);
	}

	[Test]
	public void The_new_methods_get_ids_from_what_they_declare()
	{
		BoardPerItemConstraints
			.Rules
			.AsConstraints()
			.Select(c => c.Name)
			.Should()
			.Equal("items-each", "items-each-check", "version-is-valid", "items-id-never-decreases", "items-unique-title");
		BoardPerItemConstraints.All.AsConstraints().Select(c => c.Name).Should().Equal(BoardPerItemConstraints.Rules.AsConstraints().Select(c => c.Name));
	}

	[Test]
	public void Unique_is_Unique() => SameAs(Constraints<Board>.Define.Unique(b => b.Items, i => i.Id), Constraints<Board>.Unique(b => b.Items, i => i.Id));

	[Test]
	public void Monotonic_is_Monotonic() =>
		SameAs(
			Constraints<Board>.Define.Monotonic(b => b.Version, MonotonicDirection.NonDecreasing),
			Constraints<Board>.Monotonic(b => b.Version, MonotonicDirection.NonDecreasing)
		);

	[Test]
	public void Idempotent_is_Idempotent() =>
		SameAs(Constraints<Board>.Define.Idempotent(b => b.ClearDone()), Constraints<Board>.Idempotent(b => b.ClearDone()));

	[Test]
	public void Conserves_is_Conserves() => SameAs(Constraints<Board>.Define.Conserves(b => b.Total), Constraints<Board>.Conserves(b => b.Total));

	[Test]
	public void OrderIndependent_is_OrderIndependent() =>
		SameAs(
			Constraints<Board>.Define.OrderIndependent(b => b.Items, (b, items) => b with { Items = items }, b => b.FirstId),
			Constraints<Board>.OrderIndependent(b => b.Items, (b, items) => b with { Items = items }, b => b.FirstId)
		);

	[Test]
	public void Transitions_keep_every_allowed_move()
	{
		ConstraintSet<Board> set = Constraints<Board>
			.Define
			.Transitions(b => b.State)
			.Allow(BoardState.Open, BoardState.Archived)
			.Allow(BoardState.Archived, BoardState.Open);

		var rule = set.AsConstraints().Single();
		rule.Name.Should().Be("state-transitions");
		rule.Edges.Should().Equal(("Open", "Archived"), ("Archived", "Open"));
	}

	[Test]
	public void Ids_come_from_what_each_rule_says()
	{
		BoardConstraints
			.Rules
			.AsConstraints()
			.Select(c => c.Name)
			.Should()
			.Equal("every-title-is-valid", "items-unique-id", "version-never-decreases", "clear-done-idempotent", "summary-ignores-order-of-items");
		ConstraintSet<Board> others = Constraints<Board>.Define.Conserves(b => b.Total).Monotonic(b => b.Version, MonotonicDirection.NonIncreasing);
		others.AsConstraints().Select(c => c.Name).Should().Equal("total-conserved", "version-never-increases");
	}

	[Test]
	[Arguments("Every title is valid.", "every-title-is-valid")]
	[Arguments("  An order's total: never < 0!  ", "an-orders-total-never-0")]
	[Arguments("...", null)]
	public void A_message_becomes_an_id(string message, string? id) => ConstraintName.FromMessage(message).Should().Be(id);

	[Test]
	[Arguments("b => b.Version", "version")]
	[Arguments("static (Board b) => b.Address.ZipCode", "address-zip-code")]
	[Arguments("b => b.ClearDone()", "clear-done")]
	[Arguments("b => b.Add(Max(1, 2))", "add")]
	[Arguments("b => b.Sort().Trim()", null)]
	[Arguments("b => b.Add(1).Add(2)", null)]
	[Arguments("b => b.Count + 1", null)]
	[Arguments("b => b with { Version = 0 }", null)]
	[Arguments("Board.Normalize", null)]
	[Arguments("b => b", null)]
	public void A_lambda_becomes_a_name_only_when_it_names_a_member(string lambda, string? name) => ConstraintName.FromLambda(lambda).Should().Be(name);

	[Test]
	public void A_rule_with_no_readable_name_says_how_to_name_it()
	{
		var chain = Constraints<Board>.Define.Idempotent(b => b with { Version = 0 });

		FluentActions.Invoking(chain.ToSet).Should().Throw<InvalidOperationException>().WithMessage("*Rule 1 (Idempotent) has no id*Configure*");
		chain.Configure(r => r.Named("reset-idempotent")).ToSet().AsConstraints().Single().Name.Should().Be("reset-idempotent");
	}

	[Test]
	public void Two_rules_with_one_id_are_rejected()
	{
		var chain = Constraints<Board>.Define.Unique(b => b.Items, i => i.Id).Unique(b => b.Items, i => i.Id);

		FluentActions.Invoking(chain.ToSet).Should().Throw<InvalidOperationException>().WithMessage("*Rule 2 (Unique)*'items-unique-id'*");
	}

	[Test]
	public void Configure_changes_only_the_rule_before_it()
	{
		ConstraintSet<Board> set = Constraints<Board>
			.Define
			.Unique(b => b.Items, i => i.Id)
			.Configure(r => r.Named("ids").WithSeverity(Severity.Warning))
			.Configure(r => r.Describe("Ids."))
			.Monotonic(b => b.Version, MonotonicDirection.NonDecreasing);

		var rules = set.AsConstraints();
		rules
			.Select(c => (c.Name, c.SeverityOverride, c.Description))
			.Should()
			.Equal(("ids", (Severity?)Severity.Warning, "Ids."), ("version-never-decreases", null, null));
	}

	[Test]
	public void AsSingleViolation_reports_once_and_keeps_what_each_violation_carried()
	{
		var rule = Constraints<Board>.Unique(b => b.Items, i => i.Id).AsSingleViolation("No two items share an id.");
		var set = ConstraintSet.From(("ids", rule));
		var twice = new Board([new(1, "a", false), new(1, "b", false), new(2, "c", false), new(2, "d", false)], 1);

		var violation = set.Validate(twice).Should().ContainSingle().Which;
		violation.Message.Should().Be("No two items share an id.");
		violation.Member.Should().Be("Items");
		violation.Evidence.Should().BeAssignableTo<IReadOnlyList<object?>>().Which.Should().Equal(1, 2);
		set.Report(twice).Rejected(rule).Should().BeEquivalentTo([1, 2]);
		set.Validate(Good).Should().BeEmpty();
	}

	[Test]
	public void AsSingleViolation_without_a_message_joins_them_and_takes_the_most_severe()
	{
		var rule = Constraints<Board>.Check(_ => [Violation.Warning("one"), Violation.Error("two")]).AsSingleViolation();

		rule.Check(Good, Good).Should().ContainSingle().Which.Should().Match<Violation>(v => v.Message == "one two" && v.Severity == Severity.Error);
	}

	[Test]
	public void A_branched_chain_does_not_change_its_other_branch()
	{
		var shared = Constraints<Board>.Define.Must(b => b.Version > 0, "Versioned.");
		var warned = shared.Configure(r => r.Named("soft").WithSeverity(Severity.Warning)).ToSet();
		var strict = shared.ToSet();

		warned.Validate(Bad).Select(v => (v.ConstraintId, v.Severity)).Should().Equal(("soft", Severity.Warning));
		strict.Validate(Bad).Select(v => (v.ConstraintId, v.Severity)).Should().Equal(("versioned", Severity.Error));
	}

	[Test]
	public void Add_takes_any_rule_and_leaves_the_original_alone()
	{
		var original = Constraints<Board>.CountBetween(b => b.Items, max: 1);

		ConstraintSet<Board> set = Constraints<Board>.Define.Add(original, "few-items").Configure(r => r.WithSeverity(Severity.Hint));

		set.Validate(Good).Select(v => (v.ConstraintId, v.Severity)).Should().Equal(("few-items", Severity.Hint));
		original.SeverityOverride.Should().BeNull();
	}

	[Test]
	public void The_generator_bundles_the_chain_with_the_fields_and_nothing_else()
	{
		BoardConstraints
			.All
			.AsConstraints()
			.Select(c => c.Name)
			.Should()
			.Equal(
				"every-title-is-valid",
				"items-unique-id",
				"version-never-decreases",
				"clear-done-idempotent",
				"summary-ignores-order-of-items",
				"version-is-not-negative"
			);
		BoardConstraints.Instance.All.Should().BeSameAs(BoardConstraints.All);
		BoardConstraints.Instance.Actions!.Select(a => a.Name).Should().Contain("ClearDone");
	}

	[Test]
	public void The_generated_ids_are_the_ids_the_chain_gives()
	{
		new[]
		{
			BoardConstraints.Ids.EveryTitleIsValid,
			BoardConstraints.Ids.ItemsUniqueId,
			BoardConstraints.Ids.VersionNeverDecreases,
			BoardConstraints.Ids.ClearDoneIdempotent,
			BoardConstraints.Ids.SummaryIgnoresOrderOfItems,
		}.Should().Equal(BoardConstraints.Rules.AsConstraints().Select(c => c.Name));
	}
}

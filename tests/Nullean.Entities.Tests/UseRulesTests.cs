// Use<T>(set): every T under a type is checked with that set instead of its own, at any depth.

using AwesomeAssertions;

namespace Nullean.Entities.Tests;

[Constraints]
internal sealed partial record Ink(string Color)
{
	public static readonly Constraint<Ink> Coloured = Constraints<Ink>.Always(i => i.Color.Length > 0, "Ink has a colour.");
}

internal sealed record Seal(int Size);

[Constraints<Seal>]
internal static partial class SmallSeals
{
	public static readonly Constraint<Seal> Small = Constraints<Seal>.Always(s => s.Size < 10, "A small seal.");
}

[Constraints<Seal>]
internal static partial class LargeSeals
{
	public static readonly Constraint<Seal> Large = Constraints<Seal>.Always(s => s.Size >= 10, "A large seal.");
}

// no set of its own anywhere
internal sealed record Fold(int Times);

[Constraints]
internal sealed partial record Sheet(Ink Ink);

[Constraints]
internal sealed partial record Letter(Sheet Sheet, Ink Signature);

// two sets for its seal and none for its fold, so its own rules say which run
internal sealed record Envelope(Seal Seal, Fold Fold);

internal static class Strict
{
	public static readonly ConstraintSet<Ink> BlackInk = ConstraintSet.From(("black", Constraints<Ink>.Always(i => i.Color == "black", "Black ink only.")));

	public static readonly ConstraintSet<Fold> OneFold = ConstraintSet.From(("folded-once", Constraints<Fold>.Always(f => f.Times == 1, "Folded once.")));
}

internal sealed record Contract(Letter Letter, Ink Margin);

[Constraints<Contract>]
internal static partial class ContractRules
{
	public static readonly ConstraintSet<Contract> Rules = Constraints<Contract>.Define.Use(Strict.BlackInk).Nested(c => c.Margin, Ink.Constraints);
}

[Constraints<Envelope>]
internal static partial class EnvelopeRules
{
	public static readonly ConstraintSet<Envelope> Rules = Constraints<Envelope>.Define.Use(LargeSeals.All).Use(Strict.OneFold);
}

public class UseRulesTests
{
	private static Letter Blue() => new(new(new("blue")), new("blue"));

	private static IEnumerable<string> Found<T>(ConstraintSet<T> set, T value) => set.Validate(value).Select(v => $"{v.Member}:{v.NestedConstraintId}");

	[Test]
	public void Without_Use_each_type_runs_its_own_set() => Letter.Constraints.Validate(Blue()).Should().BeEmpty();

	[Test]
	public void Use_reaches_every_depth_and_Nested_keeps_the_set_it_names() =>
		// Margin is blue too, but the author named its set
		Found(ContractRules.All, new(Blue(), new("blue"))).Should().BeEquivalentTo(["Letter.Sheet.Ink:sheet.ink.black", "Letter.Signature:signature.black"]);

	[Test]
	public void A_set_merged_or_run_elsewhere_keeps_its_Use()
	{
		var merged = ConstraintSet.Merge(
			ContractRules.Rules,
			ConstraintSet.From(("contract", Constraints<Contract>.Nested(c => c.Letter, Letter.Constraints)))
		);

		merged.Validate(new(Blue(), new("blue"))).Should().HaveCount(2);
		Letter.Constraints.Validate(Blue()).Should().BeEmpty("the Use is over once the set has run");
	}

	[Test]
	public void Use_settles_two_sets_and_gives_a_type_without_one_a_set() =>
		Found(EnvelopeRules.All, new(new(5), new(3))).Should().BeEquivalentTo(["Seal:large", "Fold:folded-once"]);

	[Test]
	public void Use_twice_for_one_type_is_rejected()
	{
		var chain = Constraints<Letter>.Define.Use(Strict.BlackInk).Use(Ink.Constraints);

		FluentActions.Invoking(chain.ToSet).Should().Throw<InvalidOperationException>().WithMessage("*Ink twice*");
	}
}

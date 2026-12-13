using AwesomeAssertions;

namespace Nullean.Entities.SourceGenerators.Tests;

public class RuleChainGeneratorTests
{
	private static string Rules(string members) =>
		$$"""
		using Nullean.Entities;

		public sealed record Basket(int Total, int Version);

		[Constraints]
		public static partial class BasketRules
		{
			{{members}}
		}
		""";

	[Test]
	public void Two_chained_rules_with_one_id_are_an_error()
	{
		var run = GeneratorTestHost.Run(
			Rules(
				"""
				public static readonly ConstraintSet<Basket> Rules = Constraints<Basket>.Define
					.Conserves(b => b.Total)
					.Conserves(b => b.Total);
				"""
			)
		);

		run.HasDiagnostic("NECG040").Should().BeTrue();
	}

	[Test]
	public void A_chained_rule_with_the_id_of_a_field_is_an_error()
	{
		var run = GeneratorTestHost.Run(
			Rules(
				"""
				public static readonly Constraint<Basket> TotalConserved = Constraints<Basket>.Conserves(b => b.Total);
				public static readonly ConstraintSet<Basket> Rules = Constraints<Basket>.Define.Conserves(b => b.Total);
				"""
			)
		);

		run.HasDiagnostic("NECG040").Should().BeTrue();
	}

	[Test]
	public void Ids_follow_Configure_and_leave_out_what_cannot_be_read()
	{
		var run = GeneratorTestHost.Run(
			Rules(
				"""
				private const string Positive = "Versions are positive.";
				private static string Computed() => "x";

				public static readonly ConstraintSet<Basket> Rules = Constraints<Basket>.Define
					.Conserves(b => b.Total)
						.Configure(rule => rule.Named("money-is-kept").WithSeverity(Severity.Warning))
					.When(b => b.Total > 0).Must(b => b.Version > 0, message: Positive)
					.Must(b => b.Total >= 0, Computed());
				"""
			)
		);

		var source = run.SingleGeneratedSource();
		source.Should().Contain("public const string MoneyIsKept = \"money-is-kept\";");
		source.Should().Contain("public const string VersionsArePositive = \"versions-are-positive\";");
		source.Split("public const string").Should().HaveCount(3);
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	[Test]
	public void A_type_can_chain_its_own_rules()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			[Constraints]
			public sealed partial record Basket(int Total)
			{
				public static readonly ConstraintSet<Basket> Rules = Constraints<Basket>.Define.Must(b => b.Total >= 0, "Never negative.");
			}
			"""
		);

		run.SingleGeneratedSource().Should().Contain("IHaveConstraints<Basket>").And.Contain("ConstraintSet.Merge(");
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	[Test]
	public void A_set_built_without_Define_is_not_a_source_of_rules()
	{
		var run = GeneratorTestHost.Run(
			Rules(
				"""
				public static readonly Constraint<Basket> NotNegative = Constraints<Basket>.Always(b => b.Total >= 0);
				public static readonly ConstraintSet<Basket> Step = ConstraintSet.From(("step", NotNegative));
				"""
			)
		);

		run.SingleGeneratedSource().Should().NotContain("Step").And.NotContain("Merge");
	}

	private static string TwoSets(string holderRules) =>
		$$"""
		using Nullean.Entities;

		public sealed record Lid(int Size);
		public sealed record Jar(Lid Lid);

		[Constraints<Lid>]
		public static partial class SmallLids;

		[Constraints<Lid>]
		public static partial class BigLids
		{
			public static readonly Constraint<Lid> Big = Constraints<Lid>.Always(l => l.Size > 9, "Big.");
		}

		[Constraints<Jar>]
		public static partial class JarRules
		{
			{{holderRules}}
		}
		""";

	[Test]
	public void A_member_type_with_two_sets_is_warned_about_and_not_run()
	{
		var run = GeneratorTestHost.Run(TwoSets(""));

		run.HasDiagnostic("NECG041").Should().BeTrue();
		run.Generated.Single(g => g.HintName.StartsWith("JarRules", StringComparison.Ordinal)).Source.Should().NotContain("Nested(");
	}

	[Test]
	public void Naming_the_set_settles_which_one_runs()
	{
		var run = GeneratorTestHost.Run(TwoSets("public static readonly Constraint<Jar> Closed = Constraints<Jar>.Nested(j => j.Lid, BigLids.All);"));

		run.HasDiagnostic("NECG041").Should().BeFalse();
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	[Test]
	public void Use_names_the_set_for_a_type_with_two_even_through_a_generated_set()
	{
		var run = GeneratorTestHost.Run(TwoSets("public static readonly ConstraintSet<Jar> Rules = Constraints<Jar>.Define.Use(BigLids.All);"));

		run.HasDiagnostic("NECG041").Should().BeFalse();
		run.Generated.Single(g => g.HintName.StartsWith("JarRules", StringComparison.Ordinal)).Source.Should().Contain("ReplaceableByUse()");
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}
}

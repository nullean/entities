using AwesomeAssertions;

namespace Nullean.Entities.SourceGenerators.Tests;

// Real end-to-end runtime behaviour is covered in tests/Nullean.Entities.Tests and
// tests/Nullean.Entities.Reactive.Tests, where the actual generator runs through the compiler's
// own analyzer pipeline on real test fixtures. These tests drive the generator in isolation
// instead, to pin down exact diagnostics and generated shape without a full build round-trip —
// and to reach failure modes (mixed kinds, generic types, ...) that a passing end-to-end fixture,
// by definition, never exercises.
public class ConstraintGeneratorShapeTests
{
	[Test]
	public void Self_attach_case_adds_IHaveConstraints_and_a_ConstraintSet_property()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public partial record Item(int Value)
			{
			    [Constraint]
			    public static readonly Constraint<Item> Positive = Constraints<Item>.Always(i => i.Value > 0, "not positive");
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("global::Nullean.Entities.IHaveConstraints<Item>");
		source.Should().Contain("global::Nullean.Entities.ConstraintSet<global::Sample.Item>");
		source.Should().Contain("global::Nullean.Entities.ConstraintSet.From(");
		source.Should().Contain("(\"positive\", Positive)");
	}

	[Test]
	public void Companion_static_class_case_gets_a_nested_TypeConstraints_with_an_Instance_singleton()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public sealed record Order(decimal Total);

			public static partial class OrderSpec
			{
			    [Constraint]
			    public static readonly Constraint<Order> TotalPositive = Constraints<Order>.Always(o => o.Total > 0, "not positive");
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().NotContain("IHaveConstraints");
		// IConstraintsFor<T> is a plain instance interface, and OrderSpec's own `All` is
		// static either way — the interface never lands on the spec class's own base list.
		source.Should().NotContain("partial class OrderSpec :");
		source.Should().Contain("struct TypeConstraints : global::Nullean.Entities.IConstraintsFor<global::Sample.Order>");
		source.Should().Contain("public static readonly TypeConstraints Instance = default;");
		source.Should().Contain("global::Nullean.Entities.ConstraintSet<global::Sample.Order>");
		// The forwarding shortcut on the spec class itself — OrderSpec.Instance, not
		// OrderSpec.TypeConstraints.Instance — so a caller never has to spell out the nested type.
		source.Should().Contain("public static readonly TypeConstraints Instance = TypeConstraints.Instance;");
	}

	[Test]
	public void Companion_non_static_class_case_also_nests_TypeConstraints_rather_than_implementing_it_directly()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public sealed record Order(decimal Total);

			public sealed partial class OrderSpec
			{
			    [Constraint]
			    public static readonly Constraint<Order> TotalPositive = Constraints<Order>.Always(o => o.Total > 0, "not positive");
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		// Unlike the old static-abstract design, a non-static spec class still gets the interface
		// nested rather than directly implemented — IConstraintsFor<T>.All is an instance
		// member, and OrderSpec.All is (and stays) static regardless of whether OrderSpec
		// itself is `static`.
		source.Should().NotContain("partial class OrderSpec :");
		source.Should().Contain("struct TypeConstraints : global::Nullean.Entities.IConstraintsFor<global::Sample.Order>");
	}

	[Test]
	public void Reactive_case_bundles_into_a_ReactiveConstraintSet_with_named_tuples_and_a_nested_TypeConstraints()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;
			using Nullean.Entities.Reactive;

			namespace Sample;

			public abstract record Ev;

			public static partial class EvSpec
			{
			    [Constraint]
			    public static readonly ReactiveConstraint<Ev> AlwaysHolds = Constraints<Ev>.Always<Ev>(_ => true);
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("struct TypeConstraints : global::Nullean.Entities.Reactive.IReactiveConstraintsFor<global::Sample.Ev>");
		source.Should().Contain("public static readonly TypeConstraints Instance = default;");
		source.Should().Contain("public static readonly TypeConstraints Instance = TypeConstraints.Instance;");
		source.Should().Contain("global::Nullean.Entities.Reactive.ReactiveConstraintSet<global::Sample.Ev>");
		source.Should().Contain("global::Nullean.Entities.Reactive.ReactiveConstraintSet.From(");
		source.Should().Contain("(\"always-holds\", AlwaysHolds)");
	}

	[Test]
	public void Non_partial_type_is_refused_with_NECG001()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public record Item(int Value)
			{
			    [Constraint]
			    public static readonly Constraint<Item> Positive = Constraints<Item>.Check(i => []);
			}
			"""
		);

		run.HasDiagnostic("NECG001").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void Non_static_member_is_refused_with_NECG002()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public partial record Item(int Value)
			{
			    [Constraint]
			    public readonly Constraint<Item> Positive = Constraints<Item>.Check(i => []);
			}
			"""
		);

		run.HasDiagnostic("NECG002").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void Wrong_member_type_is_refused_with_NECG003()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public partial record Item(int Value)
			{
			    [Constraint]
			    public static readonly int NotAConstraint = 1;
			}
			"""
		);

		run.HasDiagnostic("NECG003").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void A_generic_type_is_supported_and_its_parameters_are_carried_into_the_generated_declaration()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public partial record Box<T>(T Value)
			{
			    [Constraint]
			    public static readonly Constraint<Box<T>> NotNull = Constraints<Box<T>>.Check(b => []);
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("partial record Box<T> : global::Nullean.Entities.IHaveConstraints<Box<T>>");
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	[Test]
	public void A_generic_companion_with_fields_and_a_generic_container_are_supported()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			public sealed record Entity<TId>(TId Id, [Range(1, 9)] int Level);

			[Constraints]
			public static partial class EntityRules<TId>
			{
			    public static readonly Constraint<Entity<TId>> LevelNotFive = Constraints<Entity<TId>>.Always(e => e.Level != 5);
			}

			public partial class Holder<TKey>
			{
			    [Constraints]
			    public sealed partial record Inner([Required] string Name);
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		run.Generated.Should().HaveCount(2);
		run.Generated.Should().Contain(g => g.Source.Contains("partial class EntityRules<TId>") && g.Source.Contains("\"level-range\""));
		run.Generated.Should().Contain(g => g.Source.Contains("partial class Holder<TKey>") && g.Source.Contains("partial record Inner"));
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	[Test]
	public void Nested_containing_type_is_refused_with_NECG005()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public class Outer
			{
			    public partial record Item(int Value)
			    {
			        [Constraint]
			        public static readonly Constraint<Item> Positive = Constraints<Item>.Check(i => []);
			    }
			}
			"""
		);

		run.HasDiagnostic("NECG005").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void Mixed_sync_and_reactive_members_are_refused_with_NECG006()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;
			using Nullean.Entities.Reactive;

			namespace Sample;

			public abstract record Ev;

			public sealed record Item(int Value);

			public static partial class MixedSpec
			{
			    [Constraint]
			    public static readonly Constraint<Item> SyncOne = Constraints<Item>.Check(i => []);

			    [Constraint]
			    public static readonly ReactiveConstraint<Ev> ReactiveOne = Constraints<Ev>.Always<Ev>(_ => true);
			}
			"""
		);

		run.HasDiagnostic("NECG006").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void Inconsistent_type_argument_is_refused_with_NECG007()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public sealed record Item(int Value);

			public sealed record Order(decimal Total);

			public static partial class MixedSpec
			{
			    [Constraint]
			    public static readonly Constraint<Item> ItemRule = Constraints<Item>.Check(i => []);

			    [Constraint]
			    public static readonly Constraint<Order> OrderRule = Constraints<Order>.Check(o => []);
			}
			"""
		);

		run.HasDiagnostic("NECG007").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void One_invalid_member_blocks_generation_for_the_whole_type()
	{
		// Exhaustiveness is the point: a type with one good [Constraint] member and one bad one
		// must refuse entirely, not generate a Constraints set from the good one and silently
		// drop the bad one — that would itself be exactly the kind of drift [Constraint] exists
		// to prevent (see Diagnostics.cs).
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public partial record Item(int Value)
			{
			    [Constraint]
			    public static readonly Constraint<Item> Good = Constraints<Item>.Check(i => []);

			    [Constraint]
			    public readonly Constraint<Item> Bad = Constraints<Item>.Check(i => []);
			}
			"""
		);

		run.HasDiagnostic("NECG002").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void Constraints_attribute_on_the_type_discovers_every_eligible_static_member_with_no_per_member_tagging()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public sealed record Order(decimal Total, int Lines);

			[Constraints]
			public static partial class OrderSpec
			{
			    public static readonly Constraint<Order> TotalPositive = Constraints<Order>.Always(o => o.Total > 0, "not positive");

			    public static readonly Constraint<Order> HasLines = Constraints<Order>.Always(o => o.Lines > 0, "no lines");
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("(\"total-positive\", TotalPositive)");
		source.Should().Contain("(\"has-lines\", HasLines)");
	}

	[Test]
	public void ConstraintIgnore_excludes_an_otherwise_eligible_member_from_Constraints_attribute_discovery()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public sealed record Order(decimal Total);

			[Constraints]
			public static partial class OrderSpec
			{
			    public static readonly Constraint<Order> TotalPositive = Constraints<Order>.Always(o => o.Total > 0, "not positive");

			    // A building block combined into TotalPositive above, not a rule of its own —
			    // [ConstraintIgnore] is the escape hatch for exactly this.
			    [ConstraintIgnore]
			    public static readonly Constraint<Order> NotARuleOfItsOwn = Constraints<Order>.Always(o => true, "unused");
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("(\"total-positive\", TotalPositive)");
		source.Should().NotContain("NotARuleOfItsOwn");
	}

	[Test]
	public void Constraints_attribute_makes_any_coexisting_explicit_Constraint_tag_redundant_not_duplicated()
	{
		// A member tagged [Constraint] on a type that also carries [Constraints] is already found
		// by auto-discovery — it must appear exactly once in the generated set, not twice.
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public sealed record Order(decimal Total);

			[Constraints]
			public static partial class OrderSpec
			{
			    [Constraint]
			    public static readonly Constraint<Order> TotalPositive = Constraints<Order>.Always(o => o.Total > 0, "not positive");
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Split("\"total-positive\"").Length.Should().Be(2, "TotalPositive must be bundled exactly once, not once per attribute that mentions it");
	}

	[Test]
	public void Constraints_attribute_on_a_self_attach_type_still_adds_IHaveConstraints()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			[Constraints]
			public partial record Item(int Value)
			{
			    public static readonly Constraint<Item> Positive = Constraints<Item>.Always(i => i.Value > 0, "not positive");
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("global::Nullean.Entities.IHaveConstraints<Item>");
		source.Should().Contain("(\"positive\", Positive)");
	}

	[Test]
	public void Constraints_attribute_on_a_non_partial_type_is_still_refused_with_NECG001()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public sealed record Order(decimal Total);

			[Constraints]
			public static class OrderSpec
			{
			    public static readonly Constraint<Order> TotalPositive = Constraints<Order>.Always(o => o.Total > 0, "not positive");
			}
			"""
		);

		run.HasDiagnostic("NECG001").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void Constraints_attribute_with_no_eligible_members_generates_nothing_and_raises_no_diagnostic()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			[Constraints]
			public static partial class EmptySpec
			{
			    public static readonly int NotAConstraint = 1;
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		run.Generated.Should().BeEmpty();
	}
}

public class AnnotationGeneratorShapeTests
{
	[Test]
	public void A_Constraints_type_with_only_annotations_gets_a_generated_set_with_no_reflection()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			[Constraints]
			public partial record Person([Required] string Name, [Range(1, 9)] int Level);
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("global::Nullean.Entities.IHaveConstraints<Person>");
		source.Should().Contain("(\"name-required\", global::Nullean.Entities.Constraints<global::Sample.Person>.Always(x => x.Name,");
		source.Should().Contain("(\"level-range\"");
		source.Should().NotContain("Validator").And.NotContain("GetCustomAttribute").And.NotContain("typeof(");
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	private static string RequiredSource(string attribute, string members) =>
		$$"""
		#nullable enable
		using System.ComponentModel.DataAnnotations;
		using Nullean.Entities;

		namespace Sample;

		[Constraints{{attribute}}]
		public partial class Doc
		{
		{{members}}
		}
		""";

	[Test]
	public void A_required_or_get_only_reference_member_gets_a_null_only_Required_rule()
	{
		var run = GeneratorTestHost.Run(
			RequiredSource(
				"",
				"public required string Title { get; init; }\npublic IReadOnlyList<int> Items { get; }\npublic string Computed => \"x\";\npublic required int Count { get; init; }\npublic required string? Note { get; init; }\npublic string Plain { get; set; } = \"\";\n[ConstraintIgnore] public required string Skipped { get; init; }\npublic string Init { get; } = \"i\";"
			).Replace("using Nullean.Entities;", "using Nullean.Entities;\nusing System.Collections.Generic;")
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("(\"title-required\"").And.Contain("v => v is not null");
		source.Should().Contain("(\"items-required\"");
		source.Should().NotContain("computed-required").And.NotContain("count-required").And.NotContain("note-required");
		source.Should().NotContain("plain-required").And.NotContain("skipped-required").And.NotContain("init-required");
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	[Test]
	public void An_explicit_Required_on_a_required_member_is_the_only_rule_and_ImplicitRequired_false_turns_the_rest_off()
	{
		var both = GeneratorTestHost.Run(RequiredSource("", "[Required] public required string Title { get; init; }")).SingleGeneratedSource();
		both.Split("title-required").Length.Should().Be(2);
		both.Should().Contain("IsNullOrWhiteSpace");

		var off = GeneratorTestHost.Run(
			RequiredSource("(ImplicitRequired = false)", "public required string Title { get; init; }\n[Range(1, 2)] public int N { get; set; }")
		).SingleGeneratedSource();
		off.Should().NotContain("title-required").And.Contain("n-range");

		var companion = GeneratorTestHost.Run(
			"""
			#nullable enable
			using Nullean.Entities;

			namespace Sample;

			public class Doc { public required string Title { get; init; } }

			[Constraints<Doc>(ImplicitRequired = false)]
			public static partial class DocOff;

			[Constraints<Doc>]
			public static partial class DocOn;
			"""
		);
		var sources = companion.Generated.Select(g => g.Source).ToList();
		sources.Single(t => t.Contains("class DocOn")).Should().Contain("title-required");
		sources.Single(t => t.Contains("class DocOff")).Should().NotContain("title-required");
	}

	[Test]
	public void A_validation_attribute_that_is_not_supported_is_a_warning_not_skipped_silently()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			public sealed class NotRudeAttribute : ValidationAttribute;

			[Constraints]
			public partial record Contact([Required] string Name, [NotRude] string Note);
			"""
		);

		// a warning reaches `dotnet build` and CI; an Info diagnostic only reaches an IDE
		var warning = run.Diagnostics.Should().ContainSingle(d => d.Id == "NECG010").Which;
		warning.Severity.Should().Be(Microsoft.CodeAnalysis.DiagnosticSeverity.Warning);
		warning.GetMessage().Should().Contain("Contact.Note").And.Contain("NotRude").And.Contain("ConstraintIgnore");
		run.SingleGeneratedSource().Should().Contain("name-required");
	}

	[Test]
	public void ConstraintIgnore_acknowledges_an_attribute_that_is_not_checked()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			public sealed class NotRudeAttribute : ValidationAttribute;

			[Constraints]
			public partial record Contact([Required] string Name, [property: ConstraintIgnore, NotRude] string Note);
			"""
		);

		run.Diagnostics.Should().BeEmpty();
	}

	[Test]
	public void Every_built_in_validation_attribute_the_generator_reads_compiles_and_raises_nothing()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			public enum Colour { Red, Green }

			[Constraints]
			public sealed partial class Everything
			{
				[EmailAddress] public string? Email { get; init; }
				[Url] public string? Site { get; init; }
				[Phone] public string? Tel { get; init; }
				[Length(2, 5)] public string? Len { get; init; }
				[Length(1, 3)] public System.Collections.Generic.List<int>? Items { get; init; }
				[AllowedValues("red", "green")] public string? Shade { get; init; }
				[AllowedValues(1, 2L, Colour.Red, typeof(string), null, 'c', true, 1.5)] public object? Mixed { get; init; }
				[DeniedValues("admin")] public string? Handle { get; init; }
				[Compare(nameof(Email))] public string? EmailAgain { get; init; }
				[Base64String] public string? Blob { get; init; }
				[CreditCard] public string? Card { get; init; }
				[FileExtensions(Extensions = "png,jpg")] public string? Picture { get; init; }
				[EnumDataType(typeof(Colour))] public string? ColourName { get; init; }
				[EnumDataType(typeof(Colour))] public int ColourNumber { get; init; }
				[EnumDataType(typeof(Colour))] public Colour? ColourValue { get; init; }
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
		run
			.SingleGeneratedSource()
			.Should()
			.Contain("email-email-address")
			.And
			.Contain("site-url")
			.And
			.Contain("len-length")
			.And
			.Contain("shade-allowed-values")
			.And
			.Contain("handle-denied-values")
			.And
			.Contain("email-again-compare");
	}

	[Test]
	public void A_Compare_that_names_no_property_is_reported_not_skipped()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			[Constraints]
			public sealed partial class Form
			{
				public string? A { get; init; }
				[Compare("Nope")] public string? B { get; init; }
			}
			"""
		);

		run.Diagnostics.Should().ContainSingle(d => d.Id == "NECG010").Which.GetMessage().Should().Contain("Form.B").And.Contain("Compare");
	}

	[Test]
	public void A_message_placeholder_is_filled_from_the_attribute_and_the_display_name()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			[Constraints]
			public sealed partial class Form
			{
				[Display(Name = "Score out of ten"), Range(0, 10, ErrorMessage = "{0} must be between {1} and {2}.")] public int Score { get; init; }
				[Required, Display(Name = "Full name")] public string? Name { get; init; }
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		run.SingleGeneratedSource().Should().Contain("\"Score out of ten must be between 0 and 10.\"").And.Contain("\"The Full name field is required.\"");
	}

	[Test]
	public void A_resource_message_is_read_when_the_message_is_built()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			internal static class Texts
			{
				public static string Required => "{0} is required.";
				public static string Title => "Name";
			}

			[Constraints]
			public sealed partial class Form
			{
				[Required(ErrorMessageResourceType = typeof(Texts), ErrorMessageResourceName = nameof(Texts.Required))]
				[Display(ResourceType = typeof(Texts), Name = nameof(Texts.Title))]
				public string? Name { get; init; }
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
		run.SingleGeneratedSource().Should().Contain("AnnotationMessage.Format(global::Sample.Texts.Required, global::Sample.Texts.Title)");
	}

	[Test]
	[Arguments("ErrorMessageResourceType = typeof(Texts), ErrorMessageResourceName = \"Missing\"", "no static string property 'Missing'")]
	[Arguments("ErrorMessageResourceType = typeof(Texts)", "both must be set")]
	[Arguments("ErrorMessageResourceName = \"Required\"", "both must be set")]
	[Arguments("ErrorMessage = \"mine\", ErrorMessageResourceType = typeof(Texts), ErrorMessageResourceName = \"Required\"", "ErrorMessage is used")]
	public void A_resource_message_the_generator_cannot_read_is_reported_and_the_default_is_used(string arguments, string reason)
	{
		var run = GeneratorTestHost.Run(
			$$"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			internal static class Texts
			{
				public static string Required => "{0} is required.";
			}

			[Constraints]
			public sealed partial class Form
			{
				[Required({{arguments}})] public string? Name { get; init; }
			}
			"""
		);

		var problem = run.Diagnostics.Should().ContainSingle(d => d.Id == "NECG013").Which;
		problem.Severity.Should().Be(Microsoft.CodeAnalysis.DiagnosticSeverity.Warning);
		problem.GetMessage().Should().Contain("Form.Name").And.Contain(reason);
		run.SingleGeneratedSource().Should().Contain("name-required");
	}

	[Test]
	public void A_type_without_annotations_is_unchanged()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public partial record Item(int Value)
			{
			    [Constraint]
			    public static readonly Constraint<Item> Positive = Constraints<Item>.Always(i => i.Value > 0, "not positive");
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		run.SingleGeneratedSource().Should().NotContain("Annotation").And.Contain("(\"positive\", Positive)");
	}

	[Test]
	public void A_name_that_collides_with_a_declared_constraint_gets_an_Annotation_suffix()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			[Constraints]
			public partial record Item([Range(1, 5)] int Value)
			{
			    public static readonly Constraint<Item> ValueRange = Constraints<Item>.Always(i => i.Value != 3);
			}
			"""
		);

		var source = run.SingleGeneratedSource();
		source.Should().Contain("(\"value-range\", ValueRange)").And.Contain("\"value-range-annotation\"");
	}
}

public class NestedTypeGeneratorShapeTests
{
	[Test]
	public void A_type_nested_in_partial_types_gets_its_set_with_every_container_redeclared_partial()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public static partial class Billing
			{
			    public partial class Documents
			    {
			        public sealed partial record Line(int Quantity)
			        {
			            [Constraint]
			            public static readonly Constraint<Line> Positive = Constraints<Line>.Always(l => l.Quantity > 0);
			        }
			    }
			}
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("partial class Billing").And.Contain("partial class Documents").And.Contain("partial record Line");
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	[Test]
	public void A_container_that_is_not_partial_still_refuses_with_NECG005_naming_it()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public static class Closed
			{
			    public sealed partial record Line(int Quantity)
			    {
			        [Constraint]
			        public static readonly Constraint<Line> Positive = Constraints<Line>.Always(l => l.Quantity > 0);
			    }
			}
			"""
		);

		run.Diagnostics.Single(d => d.Id == "NECG005").GetMessage().Should().Contain("Closed");
		run.Generated.Should().BeEmpty();
	}
}

public class GenericConstraintsAttributeShapeTests
{
	[Test]
	public void A_Constraints_of_T_companion_generates_a_set_for_T_with_its_annotations()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			public sealed record Order([Required] string Number, [Range(1, 9)] int Quantity);

			[Constraints<Order>]
			public static partial class OrderRules;
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		var source = run.SingleGeneratedSource();
		source.Should().Contain("ConstraintSet<global::Sample.Order>").And.Contain("\"number-required\"").And.Contain("\"quantity-range\"");
		source.Should().Contain("TypeConstraints : global::Nullean.Entities.IConstraintsFor<global::Sample.Order>").And.NotContain("IHaveConstraints");
		run.OutputCompilation.GetDiagnostics().Where(d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error).Should().BeEmpty();
	}

	[Test]
	public void A_member_about_another_type_is_an_inconsistent_type_argument()
	{
		var run = GeneratorTestHost.Run(
			"""
			using Nullean.Entities;

			namespace Sample;

			public sealed record Order(int Quantity);
			public sealed record Customer(string Name);

			[Constraints<Order>]
			public static partial class OrderRules
			{
			    public static readonly Constraint<Customer> NamePresent = Constraints<Customer>.Always(c => c.Name.Length > 0);
			}
			"""
		);

		run.HasDiagnostic("NECG007").Should().BeTrue();
		run.Generated.Should().BeEmpty();
	}

	[Test]
	public void The_type_can_name_itself_and_then_is_self_attached()
	{
		var run = GeneratorTestHost.Run(
			"""
			using System.ComponentModel.DataAnnotations;
			using Nullean.Entities;

			namespace Sample;

			[Constraints<Order>]
			public partial record Order([Required] string Number);
			"""
		);

		run.Diagnostics.Should().BeEmpty();
		run.SingleGeneratedSource().Should().Contain("IHaveConstraints<Order>").And.Contain("\"number-required\"");
	}
}

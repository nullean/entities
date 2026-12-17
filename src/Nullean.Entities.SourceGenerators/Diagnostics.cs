// Nullean.Entities.SourceGenerators — diagnostics for the [Constraint] generator.
//
// Every one of these is an Error, not a Warning: the whole point of [Constraint] is that a set
// can never silently drift from the fields actually declared (see ConstraintGenerator.cs). A
// misuse that degraded to "warn and generate a partial set anyway" would be exactly the kind of
// silent gap the attribute exists to prevent, so a type with any invalid [Constraint] member gets
// no generated Constraints property at all until every member on it is fixed.

using Microsoft.CodeAnalysis;

namespace Nullean.Entities.SourceGenerators;

internal static class Diagnostics
{
	private const string Category = "Nullean.Entities.SourceGenerators";

	public static readonly DiagnosticDescriptor TypeMustBePartial = new(
		"NECG001",
		"Type with [Constraint] members must be partial",
		"'{0}' has [Constraint] members but is not declared partial; the generator cannot add a Constraints property to it",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	public static readonly DiagnosticDescriptor MemberMustBeStatic = new(
		"NECG002",
		"[Constraint] member must be static",
		"'{0}' is marked [Constraint] but is not static; only static fields and properties can be bundled into a Constraints set",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	public static readonly DiagnosticDescriptor UnsupportedMemberType = new(
		"NECG003",
		"[Constraint] member has an unsupported type",
		"'{0}' is marked [Constraint] but its type is neither Constraint<T> nor ReactiveConstraint<T>",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	public static readonly DiagnosticDescriptor NestedTypeNotSupported = new(
		"NECG005",
		"The type containing a nested [Constraint] type must be partial",
		"'{0}' has [Constraint] members and is nested, but its containing type '{1}' is not declared partial; the generator re-declares every containing type partial to add to it",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	public static readonly DiagnosticDescriptor MixedConstraintKinds = new(
		"NECG006",
		"[Constraint] members must be all Constraint<T> or all ReactiveConstraint<T>",
		"'{0}' mixes Constraint<T> and ReactiveConstraint<T> [Constraint] members; a single type can only bundle one kind",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	public static readonly DiagnosticDescriptor InconsistentTypeArgument = new(
		"NECG007",
		"[Constraint] members must share one type argument",
		"'{0}'s [Constraint] members don't all target the same type; every Constraint<T>/ReactiveConstraint<T> on this type must share one T",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	public static readonly DiagnosticDescriptor AlreadyValidatableObject = new(
		"NECG011",
		"Type already implements IValidatableObject",
		"'{0}' asks for ValidatableObject = true but already has an IValidatableObject.Validate method (its own or a base type's); call {0}.Constraints.Validate(this) from that method, or drop the option",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	public static readonly DiagnosticDescriptor ValidatableObjectNeedsSelf = new(
		"NECG012",
		"ValidatableObject needs a type that constrains itself",
		"'{0}' asks for ValidatableObject = true but its constraints are not about '{0}' itself; IValidatableObject can only be added to the type the rules check",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	public static readonly DiagnosticDescriptor DuplicateRuleId = new(
		"NECG040",
		"Two rules have one id",
		"'{0}' has more than one rule with the id '{1}'; name one with .Configure(rule => rule.Named(\"...\"))",
		Category,
		DiagnosticSeverity.Error,
		isEnabledByDefault: true
	);

	// A warning, not silence: the member looks validated and is not.
	public static readonly DiagnosticDescriptor AmbiguousNestedSet = new(
		"NECG041",
		"Nested type has more than one rule set",
		"'{0}.{1}' is not validated: {2} has more than one set ({3}). Name one with Nested(...), or mark the member [ConstraintIgnore].",
		Category,
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	// A warning: the code compiles and runs, it just hands the rule a default value. Not an error, since a read that only wants the field's type or is guarded is legal.
	public static readonly DiagnosticDescriptor ReadsLaterStaticField = new(
		"NECG030",
		"Constraint reads a static field declared after it",
		"'{0}' reads '{1}' while it is initialised, but '{1}' is declared below it so it is still default (null) at that point; static fields initialise in declaration order, move '{1}' above '{0}'",
		Category,
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	// A warning, not Info: an Info diagnostic reaches an IDE but not `dotnet build` or CI, and a model that reads as validated and is not is the failure to avoid. A property that
	// is on purpose not checked says so with [ConstraintIgnore].
	public static readonly DiagnosticDescriptor UnsupportedAnnotation = new(
		"NECG010",
		"Validation attribute is not turned into a constraint",
		"'{0}.{1}' has [{2}], which the generator does not turn into a constraint, so it is not checked; write it as a Constraint<T> if the rule should be checked, or mark the property [ConstraintIgnore] to say it is on purpose",
		Category,
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	// A warning: the rule is generated, with the attribute's default message instead of the one the author wrote.
	public static readonly DiagnosticDescriptor UnreadableAnnotationMessage = new(
		"NECG013",
		"Validation attribute message cannot be read",
		"'{0}.{1}' has [{2}] with a message the generator cannot read ({3}); the attribute's default message is used",
		Category,
		DiagnosticSeverity.Warning,
		isEnabledByDefault: true
	);

	// Information, not an error: a method that looks like an operation but cannot be used as an action is a method the author wrote on purpose,
	// so it never stops the set from being generated. The point is only that nothing is passed over in silence.
	public static readonly DiagnosticDescriptor ActionDeclined = new(
		"NECG020",
		"Method is not used as an action",
		"'{0}.{1}' is not used as an action: {2}",
		Category,
		DiagnosticSeverity.Info,
		isEnabledByDefault: true
	);
}

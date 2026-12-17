// Nullean.Entities.SourceGenerators — the [Constraint] generator.
//
// Finds every static field/property tagged [Constraint], groups them by containing type, and
// bundles each group into one generated `All` property:
//
//   - Constraint<T> members where the containing type IS T get IHaveConstraints<T> added to the
//     same partial declaration, so `MyType.Constraints` (not `All` — that name is for companion
//     classes, where `OrderConstraints.All` reads right and `OrderConstraints.Constraints` would
//     stutter) and `events.AttachConstraints()` both
//     just work — the "domain type declares its own rules" shape. The property is built from
//     `ConstraintSet.From((nameof(field), field), ...)`, so a constraint's name can never drift
//     from the field that declares it.
//   - Constraint<T> members on any other partial type (a companion "spec" class, T untouched) get
//     the same plain `ConstraintSet<T> All` property, plus a nested
//     `TypeConstraints : IConstraintsFor<T>` struct with a singleton `Instance` — never on the spec
//     class's own base list, even when it isn't `static`, because IConstraintsFor<T> is a plain
//     instance interface: `SpecClass.TypeConstraints.Instance` is a value a caller can pass around
//     or infer T from, which putting the interface directly on the (usually static) spec class
//     could never give you. A forwarding `public static readonly TypeConstraints Instance` on the
//     spec class itself means a caller never has to spell out `TypeConstraints` at all —
//     `SpecClass.Instance` is the same value as `SpecClass.TypeConstraints.Instance`.
//   - ReactiveConstraint<T> members get the same treatment with
//     `ReactiveConstraintSet<T> All` / a nested `TypeConstraints : IReactiveConstraintsFor<T>`
//     — there is no reactive-native self-attach interface (self-attach for reactive flows through
//     the sync core's IHaveConstraints<T> + ToReactive() instead), so every declarer goes through
//     this one path.
//
// A type with ANY invalid [Constraint] member (not static, wrong type, mixed kinds, not
// partial, nested in a type that is not partial, or an inconsistent type argument) gets no generated property at all —
// see Diagnostics.cs for why a partial, silently-incomplete set is treated as worse than a
// compile error.

using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Nullean.Entities.SourceGenerators;

[Generator(LanguageNames.CSharp)]
public sealed class ConstraintGenerator : IIncrementalGenerator
{
	private const string ConstraintAttributeMetadataName = "Nullean.Entities.ConstraintAttribute";
	private const string ConstraintsAttributeMetadataName = "Nullean.Entities.ConstraintsAttribute";
	private const string GenericConstraintsAttributeMetadataName = "Nullean.Entities.ConstraintsAttribute`1";
	private const string ConstraintIgnoreAttributeMetadataName = "Nullean.Entities.ConstraintIgnoreAttribute";
	private const string ConstraintActionAttributeMetadataName = "Nullean.Entities.ConstraintActionAttribute";

	public void Initialize(IncrementalGeneratorInitializationContext context)
	{
		var explicitMembers = context.SyntaxProvider.ForAttributeWithMetadataName(
			ConstraintAttributeMetadataName,
			predicate: static (node, _) => node is VariableDeclaratorSyntax or PropertyDeclarationSyntax,
			transform: static (ctx, ct) => Analyze(ctx, ct)
		);

		// [Constraints] on the type itself: every eligible static member is discovered by
		// reflecting over the type's own symbol rather than requiring each one to carry
		// [Constraint] — one MemberInfo array per tagged type, flattened below so it can be merged
		// with explicitMembers and fed through the exact same grouping/validation path.
		var autoDiscoveredMembers = context.SyntaxProvider.ForAttributeWithMetadataName(
			ConstraintsAttributeMetadataName,
			predicate: static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax,
			transform: static (ctx, ct) => AnalyzeAutoType(ctx, ct)
		);

		// [Constraints<T>]: the same discovery, with the type the rules are about named by the attribute.
		var genericMembers = context.SyntaxProvider.ForAttributeWithMetadataName(
			GenericConstraintsAttributeMetadataName,
			predicate: static (node, _) => node is ClassDeclarationSyntax or RecordDeclarationSyntax or StructDeclarationSyntax,
			transform: static (ctx, ct) => AnalyzeGenericType(ctx, ct)
		);

		var allAuto = autoDiscoveredMembers.Collect().Combine(genericMembers.Collect()).Select(static (pair, _) => pair.Left.AddRange(pair.Right));
		var merged = explicitMembers.Collect().Combine(allAuto).Select(static (pair, _) => Merge(pair.Left, pair.Right));

		context.RegisterSourceOutput(merged, static (spc, all) => Generate(spc, all));
	}

	private static MemberInfo Analyze(GeneratorAttributeSyntaxContext ctx, CancellationToken _)
	{
		var symbol = ctx.TargetSymbol;
		var (memberType, isStatic) = symbol switch
		{
			IFieldSymbol f => (f.Type, f.IsStatic),
			IPropertySymbol p => (p.Type, p.IsStatic),
			_ => (null!, false),
		};
		return new MemberInfo(symbol.ContainingType!, memberType, symbol.Name, isStatic, ctx.TargetNode.GetLocation());
	}

	/// <summary>
	/// For a [Constraints]-tagged type, every static field/property declared directly on it whose
	/// type is Constraint&lt;T&gt;/ReactiveConstraint&lt;TEvent&gt; is eligible — found by walking
	/// the type's own members rather than requiring [Constraint] on each one. [ConstraintIgnore]
	/// excludes an otherwise-eligible member; anything whose type doesn't match (TryClassify
	/// returns false) is silently not a candidate at all, the same as it simply never being tagged
	/// under the per-member opt-in — there is no "wrong type" diagnostic to raise here, since
	/// nothing asked for this specific member to be included.
	/// </summary>
	private static ImmutableArray<MemberInfo> AnalyzeAutoType(GeneratorAttributeSyntaxContext ctx, CancellationToken _)
	{
		if (ctx.TargetSymbol is not INamedTypeSymbol type)
		{
			return [];
		}

		var found = ImmutableArray.CreateBuilder<MemberInfo>();
		found.AddRange(AutoMembers(type, ctx.SemanticModel, _));
		// A [Constraints] type that declares no Constraint<T> field but carries DataAnnotations still gets a set: the annotations are the rules.
		var implicitRequired = ImplicitRequiredOf(ctx);
		var validatableObject = ValidatableObjectOf(ctx);
		// ValidatableObject = true is never dropped silently: a type with no rule yet still gets its (empty) set and the interface.
		// An annotation that is not read still gets its set (an empty one), so the diagnostic about it is reported: a type whose only attribute is unsupported would otherwise be skipped without a word.
		if (
			found.Count == 0 &&
			(validatableObject ||
				Annotations.For(type, "T", [], implicitRequired) is { Entries.Count: > 0 } or { Unsupported.Count: > 0 } or { Problems.Count: > 0 })
		)
		{
			found.Add(new MemberInfo(type, type, "", true, type.Locations.FirstOrDefault() ?? Location.None, AnnotationOnly: true));
		}
		var validateNested = ValidateNestedOf(ctx);
		// No rule of its own, but maybe a member whose type has a set: whether it does is only known once every set is, so Generate decides.
		if (found.Count == 0 && validateNested && Nesting.MayHold(type))
		{
			found.Add(new MemberInfo(type, type, "", true, type.Locations.FirstOrDefault() ?? Location.None, AnnotationOnly: true) { OnlyIfNested = true });
		}
		return [.. found.Select(m => m with { ImplicitRequired = implicitRequired, ValidatableObject = validatableObject, ValidateNested = validateNested }),];
	}

	/// <summary>
	/// <c>[Constraints&lt;T&gt;]</c>: the type's own static constraint members, plus a marker that says the set is about <c>T</c> whether or not any member exists, so T's
	/// DataAnnotations are bundled in and a member about some other type is caught as an inconsistent type argument.
	/// </summary>
	private static ImmutableArray<MemberInfo> AnalyzeGenericType(GeneratorAttributeSyntaxContext ctx, CancellationToken _)
	{
		if (ctx.TargetSymbol is not INamedTypeSymbol type || ctx.Attributes[0].AttributeClass?.TypeArguments.FirstOrDefault() is not { } about)
		{
			return [];
		}
		var implicitRequired = ImplicitRequiredOf(ctx);
		return [
			.. AutoMembers(type, ctx.SemanticModel, _).Select(m => m with { ImplicitRequired = implicitRequired, ValidateNested = ValidateNestedOf(ctx) }),
			new MemberInfo(
				type,
				about,
				"",
				true,
				type.Locations.FirstOrDefault() ?? Location.None,
				AnnotationOnly: true,
				AnnotationType: about,
				ImplicitRequired: implicitRequired
			)
			{ ValidateNested = ValidateNestedOf(ctx) }
		];
	}

	// ImplicitRequired = false on [Constraints] / [Constraints<T>] turns off the <Property>Required rules for required and get-only members.
	private static bool ImplicitRequiredOf(GeneratorAttributeSyntaxContext ctx) =>
		!ctx.Attributes[0].NamedArguments.Any(n => n.Key == "ImplicitRequired" && n.Value.Value is false);

	// ValidateNested = false turns off running the sets of members' own types.
	private static bool ValidateNestedOf(GeneratorAttributeSyntaxContext ctx) =>
		!ctx.Attributes[0].NamedArguments.Any(n => n.Key == "ValidateNested" && n.Value.Value is false);

	// ValidatableObject = true on [Constraints] makes the type implement IValidatableObject over its own set.
	private static bool ValidatableObjectOf(GeneratorAttributeSyntaxContext ctx) =>
		ctx.Attributes[0].NamedArguments.Any(n => n.Key == "ValidatableObject" && n.Value.Value is true);

	private static IEnumerable<MemberInfo> AutoMembers(INamedTypeSymbol type, SemanticModel model, CancellationToken ct) =>
		type
			.GetMembers()
			// An auto-property's compiler-made backing field is not a member the author wrote: the property is the member.
			.Where(m => m is IFieldSymbol { IsImplicitlyDeclared: false } or IPropertySymbol && m.IsStatic)
			.Where(m => !m.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ConstraintIgnoreAttributeMetadataName))
			.Select(
				m =>
					(Member: m, MemberType: m switch
					{
						IFieldSymbol f => f.Type,
						IPropertySymbol p => p.Type,
						_ => null!
					})
			)
			.Select(t => (t.Member, t.MemberType, Chain: Chains.Read(t.Member, model, ct)))
			.Where(t => t.Chain is not null || TryClassify(t.MemberType, out var unusedKind, out var unusedTypeArgument))
			.Select(
				t => new MemberInfo(type, t.MemberType, t.Member.Name, true, t.Member.Locations.FirstOrDefault() ?? Location.None)
				{
					LaterReads = LaterStaticReads(t.Member, type, model, ct),
					Chain = t.Chain,
					Uses = t.Chain is null ? [] : Chains.Uses(t.Member, model, ct)
				}
			);

	/// <summary>
	/// Static fields of the same type that the member's initializer reads while it runs and that are declared after it in the same file: C# initialises static
	/// fields in declaration order, so the read sees <c>default</c>. A read inside a lambda or local function is skipped, it happens when the delegate is called.
	/// </summary>
	private static ImmutableArray<LaterRead> LaterStaticReads(ISymbol member, INamedTypeSymbol type, SemanticModel model, CancellationToken ct)
	{
		var reads = ImmutableArray.CreateBuilder<LaterRead>();
		foreach (var reference in member.DeclaringSyntaxReferences)
		{
			if (reference.SyntaxTree != model.SyntaxTree)
			{
				continue;
			}
			var initializer = reference.GetSyntax(ct) switch
			{
				VariableDeclaratorSyntax v => v.Initializer?.Value,
				PropertyDeclarationSyntax p => p.Initializer?.Value,
				_ => null
			};
			if (initializer is null)
			{
				continue;
			}
			foreach (var name in initializer.DescendantNodesAndSelf(
				n => n is not AnonymousFunctionExpressionSyntax and not LocalFunctionStatementSyntax
			).OfType<IdentifierNameSyntax>())
			{
				if (
					model.GetSymbolInfo(name, ct).Symbol is IFieldSymbol { IsStatic: true, IsConst: false } field && SymbolEqualityComparer.Default.Equals(
						field.ContainingType,
						type
					) &&
					field.DeclaringSyntaxReferences.FirstOrDefault(r => r.SyntaxTree == reference.SyntaxTree) is { } declared && declared.Span.Start > reference.Span.Start
				)
				{
					reads.Add(new LaterRead(field.Name, name.GetLocation()));
				}
			}
		}
		return reads.ToImmutable();
	}

	/// <summary>
	/// A type read via [Constraints] takes over entirely for that type: its explicit [Constraint]
	/// members (if any — redundant, not an error) are dropped in favour of the auto-discovered
	/// list, so the same member is never counted twice and only one source file is ever emitted per
	/// type. A type with no [Constraints] tag is unaffected, using explicitMembers exactly as before.
	/// One consequence: a stray [Constraint] on a member whose type doesn't qualify (a mistake, on
	/// a type that also carries [Constraints]) is dropped silently rather than diagnosed — it was
	/// never going to be auto-discovered either, and [Constraint] is simply inert once [Constraints]
	/// is present on the containing type.
	/// </summary>
	private static ImmutableArray<MemberInfo> Merge(ImmutableArray<MemberInfo> explicitMembers, ImmutableArray<ImmutableArray<MemberInfo>> autoDiscovered)
	{
		var autoTypes = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
		foreach (var group in autoDiscovered)
		{
			if (group.Length > 0)
			{
				autoTypes.Add(group[0].ContainingType);
			}
		}

		return [.. explicitMembers.Where(m => !autoTypes.Contains(m.ContainingType)), .. autoDiscovered.SelectMany(g => g),];
	}

	// The types this compilation already has a set for: the type argument of every constrained member, and the type of every annotation-only companion.
	private static HashSet<ISymbol> TypesWithOwnRules(ImmutableArray<MemberInfo> members)
	{
		var types = new HashSet<ISymbol>(SymbolEqualityComparer.Default);
		foreach (var member in members)
		{
			if (member.AnnotationOnly)
			{
				types.Add(member.AnnotationType ?? member.ContainingType);
			}
			else if (member.IsStatic && Classify(member, out _, out var typeArgument))
			{
				types.Add(typeArgument);
			}
		}
		return types;
	}

	private static void Generate(SourceProductionContext spc, ImmutableArray<MemberInfo> members)
	{
		// The explicit <MemberInfo, INamedTypeSymbol> is required: SymbolEqualityComparer.Default's
		// static type only implements IEqualityComparer<ISymbol>, and contravariance lets that
		// satisfy IEqualityComparer<TKey> for any TKey : ISymbol — so without pinning TKey here,
		// overload resolution infers TKey as ISymbol instead of INamedTypeSymbol.
		var nesting = new Nesting(members.Where(m => !m.OnlyIfNested).Select(SetOf).OfType<Nesting.Set>());
		// A type with nothing but nested members has a set only when one of them does, which can make another such type's member one with a set.
		var pending = members.Where(m => m.OnlyIfNested).ToList();
		while (pending.FirstOrDefault(m => nesting.For(m.ContainingType).Any()) is { } found)
		{
			nesting.Add(new Nesting.Set(found.ContainingType, found.ContainingType));
			pending.Remove(found);
		}
		members = [.. members.Where(m => !pending.Contains(m))];
		var ownRules = TypesWithOwnRules(members);
		foreach (var group in members.GroupBy<MemberInfo, INamedTypeSymbol>(m => m.ContainingType, SymbolEqualityComparer.Default))
		{
			var containingType = group.Key;
			var groupMembers = group.ToImmutableArray();
			var anchor = groupMembers[0].Location;

			var containers = ContainerChain(containingType);

			// A nested type is supported: the types around it are re-declared partial in the generated file, so each must be partial in the source.
			if (containers.FirstOrDefault(c => !IsDeclaredPartial(c)) is { } notPartial)
			{
				spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.NestedTypeNotSupported, anchor, containingType.Name, notPartial.Name));
				continue;
			}
			if (!IsDeclaredPartial(containingType))
			{
				spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.TypeMustBePartial, anchor, containingType.Name));
				continue;
			}

			foreach (var member in groupMembers.Where(m => !m.LaterReads.IsDefault))
			{
				foreach (var read in member.LaterReads)
				{
					spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.ReadsLaterStaticField, read.Location, member.MemberName, read.FieldName));
				}
			}

			var valid = new List<(MemberInfo Member, ConstraintKind Kind, ITypeSymbol TypeArgument)>();
			var hadMemberError = false;
			foreach (var member in groupMembers)
			{
				if (member.AnnotationOnly)
				{
					valid.Add((member, ConstraintKind.Sync, member.AnnotationType ?? containingType));
					continue;
				}
				if (!member.IsStatic)
				{
					spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.MemberMustBeStatic, member.Location, member.MemberName));
					hadMemberError = true;
					continue;
				}
				if (!Classify(member, out var memberKind, out var memberTypeArgument))
				{
					spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.UnsupportedMemberType, member.Location, member.MemberName));
					hadMemberError = true;
					continue;
				}
				valid.Add((member, memberKind, memberTypeArgument));
			}
			if (valid.Count == 0)
			{
				continue;
			}

			var kinds = valid.Select(v => v.Kind).Distinct().ToArray();
			if (kinds.Length > 1)
			{
				spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.MixedConstraintKinds, anchor, containingType.Name));
				continue;
			}

			// Same reasoning as the GroupBy above: pin the type argument explicitly rather than
			// let overload resolution infer it from SymbolEqualityComparer.Default's own static type.
			var typeArgs = valid.Select(v => v.TypeArgument).Distinct<ITypeSymbol>(SymbolEqualityComparer.Default).ToArray();
			if (typeArgs.Length > 1)
			{
				spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.InconsistentTypeArgument, anchor, containingType.Name));
				continue;
			}

			if (hadMemberError)
			{
				// Some members on this type are invalid. Exhaustiveness is the entire point of
				// [Constraint] — generating a Constraints set from only the valid subset while an
				// invalid member silently isn't included would itself be exactly the kind of gap
				// the attribute exists to prevent. Refuse until every member on the type is fixed.
				continue;
			}

			var kind = kinds[0];
			var typeArgument = typeArgs[0];
			var orderedMembers = valid.Select(v => v.Member).Where(m => !m.AnnotationOnly).ToImmutableArray();
			AnnotationResult? annotations = null;
			if (kind == ConstraintKind.Sync && typeArgument is INamedTypeSymbol namedArgument)
			{
				annotations = Annotations.For(
					namedArgument,
					namedArgument.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
					[.. orderedMembers.Select(m => m.MemberName)],
					valid.All(v => v.Member.ImplicitRequired),
					ownRules,
					containingType
				);
				foreach (var problem in annotations.Problems)
				{
					spc.ReportDiagnostic(
						Diagnostic.Create(
							Diagnostics.UnreadableAnnotationMessage,
							problem.Location,
							namedArgument.Name,
							problem.Property,
							problem.Attribute,
							problem.Reason
						)
					);
				}
				foreach (var unsupported in annotations.Unsupported)
				{
					spc.ReportDiagnostic(
						Diagnostic.Create(
							Diagnostics.UnsupportedAnnotation,
							unsupported.Location,
							namedArgument.Name,
							unsupported.Property,
							unsupported.Attribute
						)
					);
				}
			}
			var validatableObject = false;
			if (groupMembers.Any(m => m.ValidatableObject))
			{
				if (kind != ConstraintKind.Sync || !SymbolEqualityComparer.Default.Equals(containingType, typeArgument))
				{
					spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.ValidatableObjectNeedsSelf, anchor, containingType.Name));
				}
				else if (ImplementsValidate(containingType))
				{
					spc.ReportDiagnostic(Diagnostic.Create(Diagnostics.AlreadyValidatableObject, anchor, containingType.Name));
				}
				else
				{
					validatableObject = true;
				}
			}
			var used = groupMembers.SelectMany(m => m.Uses.IsDefault ? [] : m.Uses).Select(nesting.AboutOf).OfType<ITypeSymbol>().ToList();
			var nested = kind == ConstraintKind.Sync && groupMembers.Any(m => m.ValidateNested) && typeArgument is INamedTypeSymbol parent
				? nesting.For(parent, used).ToList()
				: [];
			var source = kind == ConstraintKind.Sync
				? GenerateSync(
					containingType,
					typeArgument,
					orderedMembers,
					annotations,
					NestedRules(containingType, typeArgument, orderedMembers, annotations, nested, used, spc.ReportDiagnostic),
					spc.ReportDiagnostic,
					validatableObject
				)
				: GenerateReactive(containingType, typeArgument, orderedMembers);

			spc.AddSource(HintName(containingType), SourceText.From(source, Encoding.UTF8));
		}
	}

	// The set a member of a group adds to, or null when it adds to none that a parent can run.
	private static Nesting.Set? SetOf(MemberInfo member)
	{
		if (member.AnnotationOnly)
		{
			return new Nesting.Set(member.AnnotationType ?? member.ContainingType, member.ContainingType);
		}
		return member.IsStatic && Classify(member, out var kind, out var about) && kind == ConstraintKind.Sync
			? new Nesting.Set(about, member.ContainingType)
			: null;
	}

	// The rules that run a member type's own set. A member the class names in a Nested rule of its own has that rule instead.
	private static List<(string Name, string Expression)> NestedRules(
		INamedTypeSymbol containingType,
		ITypeSymbol typeArgument,
		ImmutableArray<MemberInfo> members,
		AnnotationResult? annotations,
		IReadOnlyList<Nesting.Member> nested,
		IReadOnlyCollection<ITypeSymbol> used,
		Action<Diagnostic> report
	)
	{
		var rules = new List<(string Name, string Expression)>();
		if (nested.Count == 0)
		{
			return rules;
		}
		var named = Nesting.NamedByAuthor(containingType);
		var taken = new HashSet<string>(members.Select(m => m.MemberName).Concat((annotations?.Entries ?? []).Select(e => e.Name)));
		var about = typeArgument.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		foreach (var member in nested.Where(m => !named.Contains(m.Property.Name)))
		{
			var isUsed = used.Any(u => SymbolEqualityComparer.Default.Equals(u, member.Element));
			if (member.Sets.Count > 1 && !isUsed)
			{
				report(
					Diagnostic.Create(
						Diagnostics.AmbiguousNestedSet,
						containingType.Locations.FirstOrDefault() ?? Location.None,
						typeArgument.Name,
						member.Property.Name,
						member.Element.Name,
						string.Join(", ", member.Sets.Select(s => s.Owner.Name))
					)
				);
				continue;
			}
			var name = taken.Add(member.Property.Name) ? member.Property.Name : member.Property.Name + "Nested";
			// With no set, or two, of its own there is nothing to run until the Use replaces it.
			var set = member.Sets.Count == 1
				? member.Sets[0].Expression + "!"
				: $"global::Nullean.Entities.ConstraintSet.From<{member.Element.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}>()";
			rules.Add((name, $"global::Nullean.Entities.Constraints<{about}>.Nested(x => x.{member.Property.Name}, () => {set}).ReplaceableByUse()"));
		}
		return rules;
	}

	// The types that contain this one, outermost first.
	private static ImmutableArray<INamedTypeSymbol> ContainerChain(INamedTypeSymbol type)
	{
		var chain = new List<INamedTypeSymbol>();
		for (var c = type.ContainingType; c is not null; c = c.ContainingType)
		{
			chain.Insert(0, c);
		}
		return [.. chain];
	}

	private static bool IsDeclaredPartial(INamedTypeSymbol type) =>
		type.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<TypeDeclarationSyntax>().All(t => t.Modifiers.Any(SyntaxKind.PartialKeyword));

	// A ConstraintSet<T> counts only when it is a chain (see Chains): a set built any other way is a set the author uses themselves, not a source of rules.
	private static bool Classify(MemberInfo member, out ConstraintKind kind, out ITypeSymbol typeArgument)
	{
		if (member.Chain is null)
		{
			return TryClassify(member.MemberType, out kind, out typeArgument);
		}
		kind = ConstraintKind.Sync;
		typeArgument = ((INamedTypeSymbol)member.MemberType).TypeArguments[0];
		return true;
	}

	private static bool TryClassify(ITypeSymbol memberType, out ConstraintKind kind, out ITypeSymbol typeArgument)
	{
		kind = default;
		typeArgument = null!;
		if (memberType is not INamedTypeSymbol { IsGenericType: true } named)
		{
			return false;
		}

		var original = named.OriginalDefinition;
		var ns = original.ContainingNamespace?.ToDisplayString();
		// Constraint<T, TEvidence> is a Constraint<T> that also says what it reports as evidence, so a rule can be asked "which items did you reject".
		if (ns == "Nullean.Entities" && (original.MetadataName == "Constraint`1" || original.MetadataName == "Constraint`2"))
		{
			kind = ConstraintKind.Sync;
			typeArgument = named.TypeArguments[0];
			return true;
		}
		if (original.MetadataName == "ReactiveConstraint`1" && ns == "Nullean.Entities.Reactive")
		{
			kind = ConstraintKind.Reactive;
			typeArgument = named.TypeArguments[0];
			return true;
		}
		return false;
	}

	private static string GenerateSync(
		INamedTypeSymbol type,
		ITypeSymbol typeArgument,
		ImmutableArray<MemberInfo> members,
		AnnotationResult? annotations,
		List<(string Name, string Expression)> nestedRules,
		Action<Diagnostic> report,
		bool validatableObject = false
	)
	{
		var selfAttach = SymbolEqualityComparer.Default.Equals(type, typeArgument);
		var typeArgDisplay = typeArgument.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		var actions = ActionsMember(typeArgument, typeArgDisplay);
		foreach (var declined in actions.Declined)
		{
			report(declined);
		}
		var propertyType = $"global::Nullean.Entities.ConstraintSet<{typeArgDisplay}>";
		// Self-attach (the type IS T) gets the F-bounded, static-abstract IHaveConstraints<T>
		// directly on its own base list — a domain record is never static, so this is always a
		// plain base-list addition. A companion "spec" class (T untouched) gets a nested
		// TypeConstraints struct instead — see NestedTypeConstraints for why it's never on the spec
		// class's own base list, even when the class isn't `static`.
		var (baseList, nested) = selfAttach
			? ($" : global::Nullean.Entities.IHaveConstraints<{type.Name}{TypeParameters(type)}>"
			// The type may list the interface itself (so other generators, which cannot see this one's output, know about it); then only Validate is added.
			+ (validatableObject && !Lists(type, ValidatableObjectInterface) ? ", global::System.ComponentModel.DataAnnotations.IValidatableObject" : ""), null)
			: (string.Empty, NestedTypeConstraints(type, "global::Nullean.Entities.IConstraintsFor", typeArgDisplay, propertyType, actions.Source is not null));

		(string Name, string Expression)[] annotated = [.. (annotations?.Entries ?? []).Select(e => (e.Name, e.Expression)), .. nestedRules];
		var chained = members.Any(m => m.Chain is not null);
		var ids = chained ? IdsClass(type, members, annotated.Select(e => global::Nullean.Entities.ConstraintName.Of(e.Name)), report) : null;
		var validate = validatableObject ? ValidateMethod(type, annotations) : null;

		return Emit(
			type,
			baseList,
			propertyType,
			// Self-attach is read as `Order.Constraints.Apply(...)`; a companion spec class is
			// `OrderConstraints.All` — "OrderConstraints.Constraints" would stutter.
			selfAttach ? "Constraints" : "All",
			chained
				? "global::Nullean.Entities.ConstraintSet.Merge("
				// With no rule at all (every one opted out) the type argument cannot be inferred.
				: members.Length == 0 && annotated.Length == 0
					? $"global::Nullean.Entities.ConstraintSet.From<{typeArgDisplay}>("
					: "global::Nullean.Entities.ConstraintSet.From(",
			chained
				? Segments(members, annotated)
				: [.. members.Select(m => Entry(m.MemberName, m.MemberName)), .. annotated.Select(e => Entry(e.Name, e.Expression))],
			nested,
			actions.Source,
			annotations?.Fields,
			ids is null ? validate : validate is null ? ids : $"{validate}\n\n    {ids}"
		);
	}

	private static string Entry(string name, string expression) => $"({Annotations.Quote(global::Nullean.Entities.ConstraintName.Of(name))}, {expression})";

	// The sets to merge, in declaration order: each chain as it is, and each run of single rules as a set of its own.
	private static List<string> Segments(ImmutableArray<MemberInfo> members, (string Name, string Expression)[] annotated)
	{
		var segments = new List<string>();
		var run = new List<string>();

		void Flush()
		{
			if (run.Count > 0)
			{
				segments.Add($"global::Nullean.Entities.ConstraintSet.From({string.Join(", ", run)})");
				run.Clear();
			}
		}

		foreach (var member in members)
		{
			if (member.Chain is null)
			{
				run.Add(Entry(member.MemberName, member.MemberName));
				continue;
			}
			Flush();
			segments.Add(member.MemberName);
		}
		run.AddRange(annotated.Select(e => Entry(e.Name, e.Expression)));
		Flush();
		return segments;
	}

	// A constant per chained rule whose id can be read from the syntax, so a filter or a test names a rule without repeating the string. Two rules with one id
	// are reported here: a chain would throw when it is built, and a chain merged with a field of the same id would not be noticed at all.
	private static string? IdsClass(INamedTypeSymbol type, ImmutableArray<MemberInfo> members, IEnumerable<string> annotatedIds, Action<Diagnostic> report)
	{
		var taken = new HashSet<string>(members.Where(m => m.Chain is null).Select(m => global::Nullean.Entities.ConstraintName.Of(m.MemberName)));
		taken.UnionWith(annotatedIds);
		var names = new HashSet<string>();
		var constants = new List<string>();
		foreach (var rule in members.Where(m => m.Chain is not null).SelectMany(m => m.Chain!.Value))
		{
			if (rule.Id is not { } id)
			{
				continue;
			}
			if (!taken.Add(id))
			{
				report(Diagnostic.Create(Diagnostics.DuplicateRuleId, rule.Location, type.Name, id));
				continue;
			}
			var name = Chains.Identifier(id);
			if (name != "Ids" && names.Add(name))
			{
				constants.Add($"        public const string {name} = {Annotations.Quote(id)};");
			}
		}
		return constants.Count == 0 || type.GetMembers("Ids").Length > 0
			? null
			: "/// <summary>The ids of the chained rules.</summary>\n    public static class Ids\n    {\n" + string.Join("\n", constants) + "\n    }";
	}

	private const string ValidatableObjectInterface = "System.ComponentModel.DataAnnotations.IValidatableObject";

	private static bool Lists(INamedTypeSymbol type, string interfaceName) => type.AllInterfaces.Any(i => i.ToDisplayString() == interfaceName);

	// Whether the type, or a base type, already has a Validate for IValidatableObject. Listing the interface without implementing it is not: that is the
	// way to make it visible to another generator (Microsoft.Extensions.Validation's), and this generator then writes the method.
	private static bool ImplementsValidate(INamedTypeSymbol type) =>
		type.AllInterfaces.FirstOrDefault(i => i.ToDisplayString() == ValidatableObjectInterface) is { } validatable &&
			validatable.GetMembers("Validate").FirstOrDefault() is { } validate && type.FindImplementationForInterfaceMember(validate) is not null;

	// IValidatableObject.Validate over the type's own set: every error violation becomes a ValidationResult keyed by its member. The rules generated from
	// DataAnnotations attributes are skipped, because the attributes themselves are validated by the same caller: reporting them here too would report
	// each of those errors twice. The implicit <Property>Required rules are not attributes, so nothing else reports them, and they stay. Warnings and hints
	// are not validation failures. A TimeProvider registered with the caller's services is used for the time-aware rules.
	private static string ValidateMethod(INamedTypeSymbol type, AnnotationResult? annotations)
	{
		const string Da = "global::System.ComponentModel.DataAnnotations";
		var skipped = (annotations?.Entries ?? [])
			.Where(e => e.FromAttribute)
			.Select(e => Annotations.Quote(global::Nullean.Entities.ConstraintName.Of(e.Name)))
			.ToList();
		var skip = skipped.Count == 0 ? "" : $" || violation.ConstraintId is {string.Join(" or ", skipped)}";
		return $"global::System.Collections.Generic.IEnumerable<{Da}.ValidationResult> {Da}.IValidatableObject.Validate({Da}.ValidationContext validationContext)\n" +
			"    {\n" + $"        var results = new global::System.Collections.Generic.List<{Da}.ValidationResult>();\n" +
			$"        foreach (var violation in {type.Name}{TypeParameters(type)}.Constraints.Validate(this, validationContext.GetService(typeof(global::System.TimeProvider)) as global::System.TimeProvider))\n" +
			"        {\n" + $"            if (violation.Severity != global::Nullean.Entities.Severity.Error{skip})\n" + "            {\n" +
			"                continue;\n" + "            }\n" +
			$"            results.Add(violation.Member is {{ }} member ? new {Da}.ValidationResult(violation.Message, new[] {{ member }}) : new {Da}.ValidationResult(violation.Message));\n" +
			"        }\n" + "        return results;\n" + "    }";
	}

	// What the generator found when it looked at T's methods for actions: the source of the Actions property (null when there are none), and the info
	// diagnostics for methods that look like operations but cannot be used as one, so an author sees what was passed over and why.
	private readonly record struct ActionsResult(string? Source, ImmutableArray<Diagnostic> Declined);

	// How an action reads the next T out of what a method returned: the value itself, or a member of the return type.
	private readonly record struct ActionRead(bool IsAction, string Accessor, string? DeclinedBecause)
	{
		public static ActionRead Direct { get; } = new(true, string.Empty, null);

		public static ActionRead NotAnAction { get; } = new(false, string.Empty, null);

		public static ActionRead Member(string accessor) => new(true, accessor, null);

		public static ActionRead Declined(string because) => new(false, string.Empty, because);
	}

	private static readonly string[] PreferredResultMembers = ["Value", "Result", "Next", "Current", "Entity", "Attempted"];

	/// <summary>
	/// An `Actions` property listing every public instance method on T that yields the next T and takes zero or one by-value argument: the entity's
	/// mutations as plain data (EntityActions&lt;T&gt;), so a test driver can walk its reachable states without reflection. Null when there are none.
	/// A method yields the next T when it returns T, or a generic wrapper of T (a Result&lt;T&gt;, a tuple) that has exactly one member of type T to read
	/// (or one named Value, Result, Next, Current, Entity or Attempted when it has several). [ConstraintIgnore] on a method excludes it;
	/// [ConstraintAction(nameof(Member))] names the member to read when inference would choose wrongly or decline. A method that looks like an
	/// operation but cannot be used (asynchronous, a Try-pattern, an ambiguous wrapper) is skipped with an info diagnostic naming why.
	/// </summary>
	private static ActionsResult ActionsMember(ITypeSymbol typeArgument, string typeArgDisplay)
	{
		var entries = new List<string>();
		var declined = ImmutableArray.CreateBuilder<Diagnostic>();
		foreach (var method in typeArgument.GetMembers().OfType<IMethodSymbol>())
		{
			if (
				method.MethodKind != MethodKind.Ordinary || method.IsStatic || method.IsImplicitlyDeclared ||
				!method.CanBeReferencedByName || method.IsGenericMethod || method.DeclaredAccessibility != Accessibility.Public || method.Parameters.Length >
					1 || method.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ConstraintIgnoreAttributeMetadataName)
			)
			{
				continue;
			}

			var read = ReadNext(typeArgument, method);
			if (read.DeclinedBecause is { } because)
			{
				declined.Add(
					Diagnostic.Create(Diagnostics.ActionDeclined, method.Locations.FirstOrDefault() ?? Location.None, typeArgument.Name, method.Name, because)
				);
				continue;
			}
			if (!read.IsAction)
			{
				continue;
			}
			if (method.Parameters.Length == 1 && (method.Parameters[0].RefKind != RefKind.None || method.Parameters[0].Type.IsRefLikeType))
			{
				continue;
			}

			var name = method.Name;
			if (method.Parameters.Length == 0)
			{
				entries.Add($"new global::Nullean.Entities.EntityAction<{typeArgDisplay}>(\"{name}\", null, (x, _) => x.{name}(){read.Accessor})");
			}
			else
			{
				var argDisplay = method.Parameters[0].Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
				entries.Add(
					$"new global::Nullean.Entities.EntityAction<{typeArgDisplay}>(\"{name}\", typeof({argDisplay}), (x, a) => x.{name}(({argDisplay})a!){read.Accessor})"
				);
			}
		}
		return new ActionsResult(
			entries.Count == 0
				? null
				: $"public static global::Nullean.Entities.EntityActions<{typeArgDisplay}> Actions {{ get; }} = new(\n            {string.Join(",\n            ", entries)}\n        );",
			declined.ToImmutable()
		);
	}

	// How (and whether) the method's result becomes the next T. An empty result (a wrapper's null member, a T? that is null) reads as the value the
	// operation started from: a rejected operation leaves the state as it was. First match wins: T itself; a member named by [ConstraintAction]; a tuple with one T;
	// a generic wrapper of T with one readable member of type T. Anything that mentions T and still cannot be used is declined with the reason.
	private static ActionRead ReadNext(ITypeSymbol entity, IMethodSymbol method)
	{
		var returned = method.ReturnType;
		if (SymbolEqualityComparer.Default.Equals(returned, entity))
		{
			return returned is { IsReferenceType: true, NullableAnnotation: NullableAnnotation.Annotated } ? ActionRead.Member(" ?? x") : ActionRead.Direct;
		}
		if (
			method.ReturnType.SpecialType == SpecialType.System_Boolean && method.Parameters.Any(
				p => p.RefKind == RefKind.Out && SymbolEqualityComparer.Default.Equals(p.Type, entity)
			)
		)
		{
			return ActionRead.Declined("it is a Try-method that hands the value back through an out parameter, so it has no value to return");
		}
		if (returned is not INamedTypeSymbol named || !MentionsAsTypeArgument(named, entity))
		{
			return ActionRead.NotAnAction;
		}
		if (named.Name is "Task" or "ValueTask")
		{
			return ActionRead.Declined("it is asynchronous, and an action is a synchronous function");
		}
		if (method.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == ConstraintActionAttributeMetadataName) is { } forced)
		{
			var wanted = forced.ConstructorArguments.FirstOrDefault().Value as string ?? string.Empty;
			var typed = TypedMembers(named, entity);
			var index = typed.FindIndex(m => m.Name == wanted);
			return index >= 0
				? ActionRead.Member(typed[index].Accessor)
				: ActionRead.Declined($"[ConstraintAction] names '{wanted}', which is not a readable member of type {entity.Name} on {named.Name}");
		}
		var candidates = named.IsTupleType ? TupleElementsOf(named, entity) : TypedMembers(named, entity);
		if (candidates.Count == 1)
		{
			return ActionRead.Member(candidates[0].Accessor);
		}
		if (candidates.Count == 0)
		{
			return ActionRead.Declined(
				$"it returns {named.Name}<{entity.Name}> but that has no readable member of type {entity.Name}; name one with [ConstraintAction(nameof(...))]"
			);
		}
		var (preferredName, preferredAccessor) = PreferredResultMembers.Select(p => candidates.FirstOrDefault(c => c.Name == p)).FirstOrDefault(
			c => c.Name is not null
		);
		return preferredName is not null
			? ActionRead.Member(preferredAccessor)
			: ActionRead.Declined(
				$"it returns {named.Name}<{entity.Name}> with several members of type {entity.Name} ({string.Join(", ", candidates.Select(c => c.Name))}); name one with [ConstraintAction(nameof(...))]"
			);
	}

	private static List<(string Name, string Accessor)> TupleElementsOf(INamedTypeSymbol tuple, ITypeSymbol entity)
	{
		var found = new List<(string Name, string Accessor)>();
		for (var i = 0; i < tuple.TupleElements.Length; i++)
		{
			if (SymbolEqualityComparer.Default.Equals(tuple.TupleElements[i].Type, entity))
			{
				found.Add((tuple.TupleElements[i].Name, $".Item{i + 1}"));
			}
		}
		return found;
	}

	private static bool MentionsAsTypeArgument(INamedTypeSymbol type, ITypeSymbol entity) =>
		type.IsGenericType && type.TypeArguments.Any(
			a => SymbolEqualityComparer.Default.Equals(a, entity) || (a is INamedTypeSymbol n && MentionsAsTypeArgument(n, entity))
		);

	// The public instance properties and fields of the type (and its bases) that hold a T, with the text that reads one.
	private static List<(string Name, string Accessor)> TypedMembers(INamedTypeSymbol type, ITypeSymbol entity)
	{
		var found = new List<(string Name, string Accessor)>();
		for (var t = (INamedTypeSymbol?)type; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
		{
			foreach (var member in t.GetMembers())
			{
				var (memberType, readable) = member switch
				{
					IPropertySymbol { IsStatic: false, IsIndexer: false, GetMethod.DeclaredAccessibility: Accessibility.Public } property =>
						(property.Type, true),
					IFieldSymbol { IsStatic: false, DeclaredAccessibility: Accessibility.Public } field => (field.Type, true),
					_ => (null, false)
				};
				if (!readable || memberType is null || found.Any(f => f.Name == member.Name))
				{
					continue;
				}
				var isNullableValue = memberType is INamedTypeSymbol
				{
					OriginalDefinition.SpecialType: SpecialType.System_Nullable_T
				} nullable && SymbolEqualityComparer.Default.Equals(nullable.TypeArguments[0], entity);
				if (isNullableValue)
				{
					found.Add((member.Name, $".{member.Name} ?? x"));
				}
				else if (SymbolEqualityComparer.Default.Equals(memberType, entity))
				{
					found.Add((member.Name, memberType.IsReferenceType ? $".{member.Name} ?? x" : $".{member.Name}"));
				}
			}
		}
		return found;
	}

	private static string GenerateReactive(INamedTypeSymbol type, ITypeSymbol typeArgument, ImmutableArray<MemberInfo> members)
	{
		var typeArgDisplay = typeArgument.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		var propertyType = $"global::Nullean.Entities.Reactive.ReactiveConstraintSet<{typeArgDisplay}>";
		// No reactive-native self-attach interface (see ReactiveConstraints.cs), so every declarer
		// goes through the same nested TypeConstraints path as the sync companion case.
		var nested = NestedTypeConstraints(type, "global::Nullean.Entities.Reactive.IReactiveConstraintsFor", typeArgDisplay, propertyType);

		return Emit(
			type,
			baseList: "",
			propertyType,
			"All",
			"global::Nullean.Entities.Reactive.ReactiveConstraintSet.From(",
			members.Select(m => $"({Annotations.Quote(global::Nullean.Entities.ConstraintName.Of(m.MemberName))}, {m.MemberName})"),
			nested
		);
	}

	/// <summary>
	/// A zero-size <c>TypeConstraints</c> struct nested in the spec class, implementing the given
	/// plain instance <c>I...ConstraintsFor&lt;T&gt;</c> interface and exposing a singleton
	/// <c>Instance</c>. Never placed on the spec class's own base list — the interface is an
	/// instance member, and the spec class's `All` is `static`, so the spec class itself
	/// cannot be made to implement the interface without either an unwanted instantiation or (for
	/// the usual `static class` shape) CS0714. Nesting means `SpecClass.TypeConstraints.Instance` is
	/// always available regardless of how the spec class itself is declared. <see cref="Emit"/>
	/// additionally forwards a plain `Instance` field onto the spec class itself, so a caller can
	/// write `SpecClass.Instance` without ever needing to know `TypeConstraints` exists.
	/// </summary>
	private static string NestedTypeConstraints(
		INamedTypeSymbol type,
		string interfaceName,
		string typeArgDisplay,
		string propertyType,
		bool hasActions = false
	) =>
		$"public readonly struct TypeConstraints : {interfaceName}<{typeArgDisplay}>\n" + $"    {{\n" +
			$"        public static readonly TypeConstraints Instance = default;\n" + $"\n" +
			$"        public {propertyType} All => {type.Name}{TypeParameters(type)}.All;\n"
		// The entity's mutations travel with the instance, so a test project that only sees
		// `OrderConstraints.Instance` (not the partial class itself) can still enumerate them.
		+
			(hasActions
				? $"\n        public global::Nullean.Entities.EntityActions<{typeArgDisplay}>? Actions => {type.Name}{TypeParameters(type)}.Actions;\n"
				: "") + $"    }}";

	private static string Emit(
		INamedTypeSymbol type,
		string baseList,
		string propertyType,
		string propertyName,
		string factoryCall,
		IEnumerable<string> args,
		string? nestedType = null,
		string? actionsMember = null,
		IEnumerable<string>? staticFields = null,
		string? extraMember = null
	)
	{
		var ns = type.ContainingNamespace.IsGlobalNamespace ? null : type.ContainingNamespace.ToDisplayString();
		var typeKind = TypeKindKeyword(type);
		var containers = ContainerChain(type);
		var outerIndent = ns is null ? "" : "    ";
		var indent = outerIndent + new string(' ', 4 * containers.Length);
		// A literal "\n", not Environment.NewLine (RS1035): a generator's output has to be
		// deterministic across OSes, and Environment.NewLine is exactly the kind of
		// environment-dependent read that would break that.
		var argList = string.Join($",\n{indent}            ", args);

		var sb = new StringBuilder();
		sb.AppendLine("// <auto-generated/>");
		sb.AppendLine("// Generated by Nullean.Entities.SourceGenerators from every [Constraint] member declared");
		sb.AppendLine("// on this type. Adding one there updates this set automatically — there is no separate");
		sb.AppendLine("// list to keep in sync, and no drift to catch in review.");
		sb.AppendLine("#nullable enable");
		sb.AppendLine();
		if (ns is not null)
		{
			sb.AppendLine($"namespace {ns}");
			sb.AppendLine("{");
		}
		for (var level = 0; level < containers.Length; level++)
		{
			var containerIndent = outerIndent + new string(' ', 4 * level);
			sb.AppendLine($"{containerIndent}partial {TypeKindKeyword(containers[level])} {containers[level].Name}{TypeParameters(containers[level])}");
			sb.AppendLine($"{containerIndent}{{");
		}
		sb.AppendLine($"{indent}partial {typeKind} {type.Name}{TypeParameters(type)}{baseList}");
		sb.AppendLine($"{indent}{{");
		// Declared before the property: static initializers run in textual order, and the set's lambdas read these.
		foreach (var field in staticFields ?? [])
		{
			sb.AppendLine($"{indent}    {field}");
		}
		sb.AppendLine($"{indent}    public static {propertyType} {propertyName} {{ get; }} =");
		sb.AppendLine($"{indent}        {factoryCall}");
		sb.AppendLine($"{indent}            {argList}");
		sb.AppendLine($"{indent}        );");
		if (actionsMember is not null)
		{
			sb.AppendLine();
			sb.AppendLine($"{indent}    {actionsMember}");
		}
		if (extraMember is not null)
		{
			sb.AppendLine();
			sb.AppendLine($"{indent}    {extraMember.Replace("\n", "\n" + indent)}");
		}
		if (nestedType is not null)
		{
			sb.AppendLine();
			sb.AppendLine($"{indent}    {nestedType}");
			sb.AppendLine();
			// Forwarding shortcut so a caller never has to spell out "TypeConstraints" — see
			// NestedTypeConstraints's own doc comment for why the nested struct exists at all.
			sb.AppendLine($"{indent}    public static readonly TypeConstraints Instance = TypeConstraints.Instance;");
		}
		sb.AppendLine($"{indent}}}");
		for (var level = containers.Length - 1; level >= 0; level--)
		{
			sb.AppendLine($"{outerIndent}{new string(' ', 4 * level)}}}");
		}
		if (ns is not null)
		{
			sb.AppendLine("}");
		}
		return sb.ToString();
	}

	private static string TypeKindKeyword(INamedTypeSymbol type) => type switch
	{
		{ IsRecord: true, IsValueType: true } => "record struct",
		{ IsRecord: true } => "record",
		{ IsValueType: true } => "struct",
		_ => "class",
	};

	/// <summary><c>&lt;TId, TValue&gt;</c> for a generic type, empty otherwise. Constraints on the parameters are not repeated: a partial declaration need only state them once.</summary>
	private static string TypeParameters(INamedTypeSymbol type) =>
		type.TypeParameters.Length == 0 ? "" : "<" + string.Join(", ", type.TypeParameters.Select(p => p.Name)) + ">";

	private static string HintName(INamedTypeSymbol type) =>
		$"{type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat).Replace("global::", "").Replace('<', '{').Replace('>', '}').Replace(", ", ",")}.Constraints.g.cs";

	private enum ConstraintKind
	{
		Sync,
		Reactive,
	}

	private sealed record MemberInfo(
		INamedTypeSymbol ContainingType,
		ITypeSymbol MemberType,
		string MemberName,
		bool IsStatic,
		Location Location,
		bool AnnotationOnly = false,
		ITypeSymbol? AnnotationType = null,
		bool ImplicitRequired = true,
		bool ValidatableObject = false
	)
	{
		public ImmutableArray<LaterRead> LaterReads { get; init; }

		public bool ValidateNested { get; init; }

		/// <summary>A marker for a type with no rule of its own, which gets a set only when a member's type has one.</summary>
		public bool OnlyIfNested { get; init; }

		/// <summary>Set for a <c>ConstraintSet&lt;T&gt;</c> member declared as a rule chain.</summary>
		public ImmutableArray<ChainedRule>? Chain { get; init; }

		public ImmutableArray<UsedSet> Uses { get; init; } = [];
	}

	private sealed record LaterRead(string FieldName, Location Location);
}

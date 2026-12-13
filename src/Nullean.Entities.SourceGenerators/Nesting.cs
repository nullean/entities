// Which members of a type hold a value that has a rule set of its own: the sets this compilation declares (on the type itself, or on a companion about it),
// and the sets a referenced assembly's types carry themselves. A companion in a referenced assembly cannot be found without searching every type of it,
// so it is named with Nested(...).

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Nullean.Entities.SourceGenerators;

internal sealed class Nesting
{
	/// <summary>A set about <paramref name="About"/>, declared by <paramref name="Owner"/>.</summary>
	public sealed record Set(ITypeSymbol About, INamedTypeSymbol Owner)
	{
		public bool IsSelf => SymbolEqualityComparer.Default.Equals(About, Owner);

		public string Expression => Owner.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + (IsSelf ? ".Constraints" : ".All");
	}

	/// <summary>A property of a parent, the type it holds (itself, its items or its values) and the sets that could check it.</summary>
	public sealed record Member(IPropertySymbol Property, ITypeSymbol Element, IReadOnlyList<Set> Sets);

	private readonly List<Set> _sets = [];

	public Nesting(IEnumerable<Set> sets)
	{
		foreach (var set in sets)
		{
			Add(set);
		}
	}

	public void Add(Set set)
	{
		if (!_sets.Any(s => Same(s.About, set.About) && Same(s.Owner, set.Owner)))
		{
			_sets.Add(set);
		}
	}

	private static bool Same(ISymbol a, ISymbol b) => SymbolEqualityComparer.Default.Equals(a, b);

	/// <summary>The type a <c>Use</c> names, from the sets known here when the call only said whose set it passes.</summary>
	public ITypeSymbol? AboutOf(UsedSet used) => used.About ?? _sets.FirstOrDefault(s => Same(s.Owner, used.Owner!))?.About;

	public IEnumerable<Member> For(INamedTypeSymbol parent, IReadOnlyCollection<ITypeSymbol>? used = null)
	{
		foreach (var property in Properties(parent))
		{
			if (Element(property.Type) is not { } element)
			{
				continue;
			}
			var sets = SetsAbout(element);
			// a type the class has a Use for needs a rule for it to replace, with or without a set of its own
			if (sets.Count > 0 || used?.Any(u => Same(u, element)) == true)
			{
				yield return new Member(property, element, sets);
			}
		}
	}

	// The type's own set wins over any companion: it is the one attached to the type.
	private IReadOnlyList<Set> SetsAbout(INamedTypeSymbol element)
	{
		var declared = _sets.Where(s => Same(s.About, element)).ToList();
		if (declared.FirstOrDefault(s => s.IsSelf) is { } own)
		{
			return [own];
		}
		var carriesItsOwn = element.AllInterfaces.Any(
			i => i is { MetadataName: "IHaveConstraints`1", TypeArguments.Length: 1 } && i.ContainingNamespace?.ToDisplayString() == "Nullean.Entities" && Same(
				i.TypeArguments[0],
				element
			)
		);
		if (carriesItsOwn)
		{
			return [new Set(element, element)];
		}
		return [.. declared.Where(s => IsReachable(s.Owner))];
	}

	private static bool IsReachable(INamedTypeSymbol type)
	{
		for (var t = (INamedTypeSymbol?)type; t is not null; t = t.ContainingType)
		{
			if (t.IsGenericType || t.DeclaredAccessibility is Accessibility.Private or Accessibility.Protected or Accessibility.ProtectedAndInternal)
			{
				return false;
			}
		}
		return true;
	}

	// The public properties the type (and its bases) keeps: a computed view holds the same values as the member it is computed from.
	private static IEnumerable<IPropertySymbol> Properties(INamedTypeSymbol type)
	{
		var seen = new HashSet<string>();
		for (var t = (INamedTypeSymbol?)type; t is not null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
		{
			foreach (var property in t.GetMembers().OfType<IPropertySymbol>())
			{
				if (
					property is
					{
						IsStatic: false,
						IsIndexer: false,
						DeclaredAccessibility: Accessibility.Public,
						GetMethod.DeclaredAccessibility: Accessibility.Public
					} && seen.Add(property.Name) && Annotations.IsStored(property) &&
					!property.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "Nullean.Entities.ConstraintIgnoreAttribute")
				)
				{
					yield return property;
				}
			}
		}
	}

	// What a member of this type holds: the value of a dictionary, the item of a collection, or the value itself.
	private static INamedTypeSymbol? Element(ITypeSymbol type)
	{
		if (type is not INamedTypeSymbol named || named.SpecialType == SpecialType.System_String)
		{
			return null;
		}
		if (named.OriginalDefinition.SpecialType == SpecialType.System_Nullable_T)
		{
			return named.TypeArguments[0] as INamedTypeSymbol;
		}
		var all = named.AllInterfaces.Concat([named]).ToList();
		var dictionary = all.FirstOrDefault(
			i =>
				i.OriginalDefinition.ToDisplayString() is "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>" or "System.Collections.Generic.IDictionary<TKey, TValue>"
		);
		var held = dictionary is not null
			? dictionary.TypeArguments[1]
			: all.FirstOrDefault(i => i.OriginalDefinition.SpecialType == SpecialType.System_Collections_Generic_IEnumerable_T)?.TypeArguments[0] ?? named;
		return held.WithNullableAnnotation(NullableAnnotation.None) as INamedTypeSymbol;
	}

	/// <summary>Whether any member could hold a value with a set of its own: a type of the author's (or a referenced library's), not a framework one.</summary>
	public static bool MayHold(INamedTypeSymbol type) =>
		Properties(type).Any(p =>
		{
			var ns = Element(p.Type)?.ContainingNamespace?.ToDisplayString();
			return ns is not null && ns != "System" && !ns.StartsWith("System.", StringComparison.Ordinal);
		});

	/// <summary>The properties the class has a <c>Nested</c> rule of its own for, read from the initializers of its static members.</summary>
	public static HashSet<string> NamedByAuthor(INamedTypeSymbol type)
	{
		var named = new HashSet<string>();
		foreach (var member in type.GetMembers().Where(m => m.IsStatic && m is IFieldSymbol or IPropertySymbol))
		{
			foreach (var reference in member.DeclaringSyntaxReferences)
			{
				foreach (var call in reference.GetSyntax().DescendantNodes().OfType<InvocationExpressionSyntax>())
				{
					var method = call.Expression switch
					{
						MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
						SimpleNameSyntax simple => simple.Identifier.ValueText,
						_ => null
					};
					if (
						method == "Nested" && call.ArgumentList.Arguments.Count > 0 &&
						call.ArgumentList.Arguments[0].Expression is SimpleLambdaExpressionSyntax { ExpressionBody: MemberAccessExpressionSyntax body } lambda &&
						body.Expression is IdentifierNameSyntax target && target.Identifier.ValueText == lambda.Parameter.Identifier.ValueText
					)
					{
						_ = named.Add(body.Name.Identifier.ValueText);
					}
				}
			}
		}
		return named;
	}
}

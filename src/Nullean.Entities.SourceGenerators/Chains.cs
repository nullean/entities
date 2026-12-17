// Reads a rule chain (Constraints<T>.Define.Must(...).Unique(...)) from the initializer of a static ConstraintSet<T> member: that it is one, and the id
// each rule will get. The ids come from the same functions the library uses (ConstraintName), applied to the same text CallerArgumentExpression captures.
// An id that cannot be known from the syntax (a message built at run time, a rule added without a name) is left out; the library still names or rejects it.

using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Names = Nullean.Entities.ConstraintName;

namespace Nullean.Entities.SourceGenerators;

internal readonly record struct ChainedRule(string? Id, Location Location);

/// <summary>
/// A <c>Use</c> in a chain: the type it names, when that can be read here, and otherwise the class whose generated set it passes (<c>TagRules.All</c>),
/// which says the type once every set is known. The generated member does not exist while the generator runs, so the call itself does not bind.
/// </summary>
internal readonly record struct UsedSet(ITypeSymbol? About, INamedTypeSymbol? Owner);

internal static class Chains
{
	/// <summary>The <c>Use</c> calls of the chain that initialises <paramref name="member"/>; empty when it is not a chain.</summary>
	public static ImmutableArray<UsedSet> Uses(ISymbol member, SemanticModel model, CancellationToken ct)
	{
		if (Find(member, model, ct) is not var (calls, semantics))
		{
			return [];
		}
		var used = ImmutableArray.CreateBuilder<UsedSet>();
		foreach (var call in calls)
		{
			if (
				call.Expression is not MemberAccessExpressionSyntax { Name: var name } || name.Identifier.ValueText != "Use" || call
					.ArgumentList
					.Arguments
					.Count != 1
			)
			{
				continue;
			}
			var argument = call.ArgumentList.Arguments[0].Expression;
			if (name is GenericNameSyntax { TypeArgumentList.Arguments.Count: 1 } generic)
			{
				used.Add(new UsedSet(semantics.GetTypeInfo(generic.TypeArgumentList.Arguments[0], ct).Type, null));
			}
			else if (
				semantics.GetTypeInfo(argument, ct).Type is INamedTypeSymbol
				{
					MetadataName: "ConstraintSet`1",
					TypeKind: not TypeKind.Error
				} set && set.TypeArguments[0].TypeKind != TypeKind.Error
			)
			{
				used.Add(new UsedSet(set.TypeArguments[0], null));
			}
			else if (argument is MemberAccessExpressionSyntax { Expression: var owner } && semantics.GetSymbolInfo(owner, ct).Symbol is INamedTypeSymbol type)
			{
				used.Add(new UsedSet(null, type));
			}
		}
		return used.ToImmutable();
	}

	/// <summary>The rules of the chain that initialises <paramref name="member"/>, or null when it is not a <c>ConstraintSet&lt;T&gt;</c> built from <c>Define</c>.</summary>
	public static ImmutableArray<ChainedRule>? Read(ISymbol member, SemanticModel model, CancellationToken ct)
	{
		var type = member switch
		{
			IFieldSymbol f => f.Type,
			IPropertySymbol p => p.Type,
			_ => null
		};
		if (type is not INamedTypeSymbol { MetadataName: "ConstraintSet`1" } named || named.ContainingNamespace?.ToDisplayString() != "Nullean.Entities")
		{
			return null;
		}
		return Find(member, model, ct) is var (calls, semantics) ? Rules(calls, semantics, ct) : null;
	}

	private static (List<InvocationExpressionSyntax> Calls, SemanticModel Model)? Find(ISymbol member, SemanticModel model, CancellationToken ct)
	{
		foreach (var reference in member.DeclaringSyntaxReferences)
		{
			var initializer = reference.GetSyntax(ct) switch
			{
				VariableDeclaratorSyntax v => v.Initializer?.Value,
				PropertyDeclarationSyntax p => p.Initializer?.Value ?? p.ExpressionBody?.Expression,
				_ => null
			};
			if (initializer is null)
			{
				continue;
			}
			// A partial type's member declared in another file than the attribute has that file's semantic model.
#pragma warning disable RS1030
			var semantics = initializer.SyntaxTree == model.SyntaxTree ? model : model.Compilation.GetSemanticModel(initializer.SyntaxTree);
#pragma warning restore RS1030
			if (Calls(initializer, semantics, ct) is { } calls)
			{
				return (calls, semantics);
			}
		}
		return null;
	}

	// The calls of the chain in the order written, or null when the expression does not start at Constraints<T>.Define.
	private static List<InvocationExpressionSyntax>? Calls(ExpressionSyntax expression, SemanticModel model, CancellationToken ct)
	{
		var calls = new List<InvocationExpressionSyntax>();
		var current = expression;
		while (true)
		{
			if (current is SimpleNameSyntax or MemberAccessExpressionSyntax && IsDefine(model.GetSymbolInfo(current, ct).Symbol))
			{
				calls.Reverse();
				return calls;
			}
			switch (current)
			{
				case InvocationExpressionSyntax invocation:
					calls.Add(invocation);
					current = invocation.Expression;
					break;
				case MemberAccessExpressionSyntax access:
					current = access.Expression;
					break;
				case ParenthesizedExpressionSyntax parenthesized:
					current = parenthesized.Expression;
					break;
				default:
					return null;
			}
		}
	}

	private static bool IsDefine(ISymbol? symbol) =>
		symbol is IPropertySymbol
		{
			Name: "Define",
			ContainingType.MetadataName: "Constraints`1"
		} property && property.ContainingNamespace?.ToDisplayString() == "Nullean.Entities";

	private static ImmutableArray<ChainedRule> Rules(List<InvocationExpressionSyntax> calls, SemanticModel model, CancellationToken ct)
	{
		var rules = new List<ChainedRule>();
		foreach (var call in calls)
		{
			if (call.Expression is not MemberAccessExpressionSyntax access)
			{
				continue;
			}
			var args = call.ArgumentList.Arguments;

			ExpressionSyntax? Arg(string name, int position) =>
				args.FirstOrDefault(a => a.NameColon?.Name.Identifier.ValueText == name)?.Expression ??
					(position < args.Count && args[position].NameColon is null ? args[position].Expression : null);

			string? Text(string name, int position) => Arg(name, position)?.ToString();

			string? Constant(ExpressionSyntax? e) => e is null ? null : model.GetConstantValue(e, ct).Value as string;

			var location = access.Name.GetLocation();

			void Declare(string? id) => rules.Add(new ChainedRule(id, location));

			switch (access.Name.Identifier.ValueText)
			{
				case "Must":
					Declare(Constant(Arg("message", args.Count == 3 ? 2 : 1)) is { } said ? Names.FromMessage(said) : null);
					break;
				case "Each":
					// a message written out names the rule; one built from the item has only the items to go by
					Declare(Constant(Arg("message", 2)) is { } each ? Names.FromMessage(each) : Names.Each(Text("items", 0)));
					break;
				case "EachCheck":
					Declare(Names.EachCheck(Text("items", 0)));
					break;
				case "Check":
					Declare(null);
					break;
				case "MonotonicPerKey":
					var perKey = Text("direction", 3);
					Declare(
						perKey?.EndsWith("NonDecreasing", StringComparison.Ordinal) == true
							? Names.MonotonicPerKey(Text("items", 0), Text("value", 2), true)
							: perKey?.EndsWith("NonIncreasing", StringComparison.Ordinal) == true
								? Names.MonotonicPerKey(Text("items", 0), Text("value", 2), false)
								: null
					);
					break;
				case "Unique":
					Declare(Names.Unique(Text("items", 0), Text("key", 1)));
					break;
				case "Monotonic":
					var direction = Text("direction", 1);
					Declare(
						direction?.EndsWith("NonDecreasing", StringComparison.Ordinal) == true
							? Names.Monotonic(Text("selector", 0), true)
							: direction?.EndsWith("NonIncreasing", StringComparison.Ordinal) == true ? Names.Monotonic(Text("selector", 0), false) : null
					);
					break;
				case "Idempotent":
					Declare(Names.Idempotent(Text("action", 0)));
					break;
				case "Conserves":
					Declare(Names.Conserves(Text("selector", 0)));
					break;
				case "OrderIndependent":
					Declare(Names.OrderIndependent(Text("items", 0), Text("result", 2)));
					break;
				case "Transitions":
					Declare(Names.Transitions(Text("selector", 0)));
					break;
				case "Nested":
					Declare(Names.FromLambda(args.Count > 0 ? args[0].Expression.ToString() : null));
					break;
				case "Add":
					Declare(Constant(Arg("name", 1)));
					break;
				case "Configure" when rules.Count > 0:
					var last = rules[rules.Count - 1];
					if (Arg("configure", 0) is not AnonymousFunctionExpressionSyntax lambda)
					{
						rules[rules.Count - 1] = last with { Id = null };
						break;
					}
					// The outermost Named wins, and in source order it is the last one.
					var renamed = lambda
						.DescendantNodes()
						.OfType<InvocationExpressionSyntax>()
						.Where(i => i.Expression is MemberAccessExpressionSyntax { Name.Identifier.ValueText: "Named" } && i.ArgumentList.Arguments.Count == 1)
						.OrderBy(i => i.Span.End)
						.LastOrDefault();
					if (renamed is not null)
					{
						rules[rules.Count - 1] = new ChainedRule(Constant(renamed.ArgumentList.Arguments[0].Expression), renamed.GetLocation());
					}
					break;
			}
		}
		return [.. rules];
	}

	/// <summary><c>version-never-decreases</c> as a member name: <c>VersionNeverDecreases</c>.</summary>
	public static string Identifier(string id)
	{
		var parts = id.Split(['-', '_', ' ', '.', '/', ':'], StringSplitOptions.RemoveEmptyEntries);
		var name = new string([.. string.Concat(parts.Select(p => char.ToUpperInvariant(p[0]) + p.Substring(1))).Where(char.IsLetterOrDigit)]);
		return name.Length == 0 || char.IsDigit(name[0]) ? "_" + name : name;
	}
}

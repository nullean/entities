// Nullean.Entities.SourceGenerators — DataAnnotations as constraints.
//
// Every public property of T (and every primary-constructor parameter of a record or class that has one) carrying [Required], [Range], [StringLength],
// [MaxLength], [MinLength], [Length], [RegularExpression], [EmailAddress], [Url], [Phone], [Base64String], [CreditCard], [FileExtensions], [AllowedValues],
// [DeniedValues], [Compare] or [EnumDataType] becomes one Constraint<T> in the generated set, named <Property><Attribute> (NameRequired, AgeRange, ...) and
// reporting the property as Violation.Member. The code is plain C# with no reflection and no System.ComponentModel.DataAnnotations call at runtime, so it
// is trim and AOT safe. The message is the attribute's: ErrorMessage with {0} the display name ([Display(Name = ...)] or the property name) and {1}, {2} what
// the attribute says, or the default text of the attribute. A message from a resource (ErrorMessageResourceType and ErrorMessageResourceName, or a
// [Display(ResourceType = ...)] name) is read from its static string property when the message is built, so it follows the culture of the thread that
// validates; one the generator cannot read is reported as NECG013 and the default text is used.
//
// The meaning of each attribute is the one DataAnnotations gives it, including its leniency: a null passes every attribute except [Required] (null
// is the business of [Required] alone), an empty string passes [RegularExpression], and [RegularExpression] must match the whole string.
// A member that must be set also gets a null-only rule <Property>Required unless it has an explicit [Required]: a non-nullable reference property declared `required`,
// or a get-only auto property (only a constructor can set it). Value types, Nullable<T> and `T?` references get none; opt out with ImplicitRequired = false.
// [ConstraintIgnore] on a property leaves its annotations out. Any other ValidationAttribute is reported as a warning (NECG010) rather than skipped
// silently: a model that reads as validated and is not is the failure to avoid, and [ConstraintIgnore] on the property is the way to say it is on purpose.

using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Nullean.Entities.SourceGenerators;

// FromAttribute: the rule is the meaning of a DataAnnotations attribute (not an implicit <Property>Required rule), so a DataAnnotations validator already reports it.
internal sealed record AnnotationEntry(string Name, string Expression, bool FromAttribute = false);

internal sealed record UnsupportedAnnotation(string Property, string Attribute, Location Location);

// A message the generator could not read from a resource, so the attribute's default text is used instead.
internal sealed record AnnotationProblem(string Property, string Attribute, string Reason, Location Location);

internal sealed record AnnotationResult(
	System.Collections.Generic.List<AnnotationEntry> Entries,
	System.Collections.Generic.List<string> Fields,
	System.Collections.Generic.List<UnsupportedAnnotation> Unsupported,
	System.Collections.Generic.List<AnnotationProblem> Problems
);

internal static class Annotations
{
	private const string Ns = "System.ComponentModel.DataAnnotations.";
	private const string ConstraintIgnore = "Nullean.Entities.ConstraintIgnoreAttribute";

	public static AnnotationResult For(
		INamedTypeSymbol type,
		string typeArgDisplay,
		System.Collections.Generic.ICollection<string> takenNames,
		bool implicitRequired = true,
		System.Collections.Generic.HashSet<ISymbol>? ownRules = null,
		INamedTypeSymbol? generatedInto = null
	)
	{
		var result = new AnnotationResult([], [], [], []);
		var from = generatedInto?.ContainingAssembly ?? type.ContainingAssembly;
		var names = new System.Collections.Generic.HashSet<string>(takenNames);
		var parameters = PrimaryConstructorParameters(type);

		foreach (var property in type.GetMembers().OfType<IPropertySymbol>())
		{
			if (property.IsStatic || property.IsIndexer || property.DeclaredAccessibility != Accessibility.Public || property.GetMethod is null)
			{
				continue;
			}
			var attributes = property.GetAttributes().ToList();
			if (parameters.TryGetValue(property.Name, out var parameter))
			{
				attributes.AddRange(parameter.GetAttributes());
			}
			if (attributes.Any(a => a.AttributeClass?.ToDisplayString() == ConstraintIgnore))
			{
				continue;
			}
			var hasExplicitRequired = attributes.Any(a => a.AttributeClass?.ToDisplayString() == Ns + "RequiredAttribute");
			var context = new Context(property, attributes, from, type, result.Problems);
			// Only this rule is a prerequisite: for a required or get-only member a null is a hole in the object, which the other rules were not written
			// to read. An explicit [Required] also rejects an empty string, which they can read, so it does not stop them.
			if (implicitRequired && !hasExplicitRequired && MustBeSet(property))
			{
				result.Entries.Add(
					new AnnotationEntry(
						Unique(names, property.Name + "Required"),
						$"global::Nullean.Entities.Constraints<{typeArgDisplay}>.Always(x => x.{property.Name}, v => v is not null, {context.Message(null, "The {0} field is required.")}).AsPrerequisite()"
					)
				);
			}
			foreach (var attribute in attributes)
			{
				var cls = attribute.AttributeClass;
				if (cls is null)
				{
					continue;
				}
				var full = cls.ToDisplayString();
				var entry = full switch
				{
					Ns + "RequiredAttribute" => Required(context, attribute),
					Ns + "RangeAttribute" => Range(context, attribute),
					Ns + "StringLengthAttribute" => StringLength(context, attribute),
					Ns + "MaxLengthAttribute" => MaxMin(context, attribute, max: true),
					Ns + "MinLengthAttribute" => MaxMin(context, attribute, max: false),
					Ns + "LengthAttribute" => Length(context, attribute),
					Ns + "RegularExpressionAttribute" => Pattern(context, attribute, result.Fields),
					Ns + "EmailAddressAttribute" => Text(context, attribute, "EmailAddress", "IsEmail", "The {0} field is not a valid e-mail address."),
					Ns + "UrlAttribute" => Text(context, attribute, "Url", "IsUrl", "The {0} field is not a valid fully-qualified http, https, or ftp URL."),
					Ns + "PhoneAttribute" => Text(context, attribute, "Phone", "IsPhone", "The {0} field is not a valid phone number."),
					Ns + "Base64StringAttribute" => Text(context, attribute, "Base64String", "IsBase64", "The {0} field is not a valid Base64 encoding."),
					Ns + "CreditCardAttribute" => Text(context, attribute, "CreditCard", "IsCreditCard", "The {0} field is not a valid credit card number."),
					Ns + "FileExtensionsAttribute" => FileExtensions(context, attribute, result.Fields),
					"System.ComponentModel.DataAnnotations.AllowedValuesAttribute" => Values(context, attribute, allowed: true, result.Fields),
					"System.ComponentModel.DataAnnotations.DeniedValuesAttribute" => Values(context, attribute, allowed: false, result.Fields),
					Ns + "CompareAttribute" => Compare(context, attribute),
					Ns + "EnumDataTypeAttribute" => EnumDataType(context, attribute),
					_ => null,
				};
				if (entry is { } built)
				{
					var name = Unique(names, property.Name + built.Suffix);
					result.Entries.Add(
						new AnnotationEntry(
							name,
							$"global::Nullean.Entities.Constraints<{typeArgDisplay}>.Always({built.Select}, {built.Predicate}, {built.Message}{(built.Member is null ? "" : ", member: " + Quote(built.Member))})",
							FromAttribute: true
						)
					);
				}
				else if (IsValidationAttribute(cls))
				{
					result.Unsupported.Add(new UnsupportedAnnotation(property.Name, cls.Name, property.Locations.FirstOrDefault() ?? Location.None));
				}
			}
		}
		if (implicitRequired)
		{
			AddNestedRequired(type, typeArgDisplay, names, result, ownRules);
		}
		return result;
	}

	// The members that must be set on the types this type holds (a nested object, the items of a list, the values of a dictionary), so a hole in a
	// nested object is reported by the set that owns it without anyone adding an attribute to the nested type. A nested type that has a set of its own
	// (ownRules) is left to that set: reporting its members here too would report one hole twice, under two names. The positional members of the type
	// (a record's primary constructor) are left alone as well: they are the parts a pair or a wrapper is made of, each with its own rules. Rules are named after the path
	// (EnvironmentsNameRequired) and are prerequisites, like the ones for the type's own members.
	private const int MaxNestedDepth = 3;

	private static void AddNestedRequired(
		INamedTypeSymbol root,
		string typeArgDisplay,
		System.Collections.Generic.HashSet<string> names,
		AnnotationResult result,
		System.Collections.Generic.HashSet<ISymbol>? ownRules
	)
	{
		var positional = PrimaryConstructorParameters(root);
		foreach (var property in root.GetMembers().OfType<IPropertySymbol>())
		{
			if (property.IsStatic || property.IsIndexer || property.DeclaredAccessibility != Accessibility.Public || property.GetMethod is null)
			{
				continue;
			}
			if (property.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ConstraintIgnore) || positional.ContainsKey(property.Name))
			{
				continue;
			}
			if (!IsStored(property) || HeldType(property.Type) is not { } held)
			{
				continue;
			}
			var visited = new System.Collections.Generic.HashSet<ISymbol>(SymbolEqualityComparer.Default) { root };
			Walk(held.Element, held.Shape, property.Name, "x." + property.Name, property.Name, 1, visited);

			void Walk(
				INamedTypeSymbol element,
				Shape shape,
				string path,
				string access,
				string displayPath,
				int depth,
				System.Collections.Generic.HashSet<ISymbol> seen
			)
			{
				if (ownRules is not null && ownRules.Contains(element))
				{
					return;
				}
				if (!seen.Add(element))
				{
					return;
				}
				foreach (var member in element.GetMembers().OfType<IPropertySymbol>())
				{
					if (member.IsStatic || member.IsIndexer || member.DeclaredAccessibility != Accessibility.Public || member.GetMethod is null)
					{
						continue;
					}
					if (member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == ConstraintIgnore))
					{
						continue;
					}
					var memberDisplay = shape == Shape.Single ? $"{displayPath}.{member.Name}" : $"{displayPath}[].{member.Name}";
					if (MustBeSet(member))
					{
						var predicate = shape switch
						{
							Shape.Single => $"v => v is null || v.{member.Name} is not null",
							Shape.DictionaryValues =>
								$"v => v is null || global::System.Linq.Enumerable.All(v.Values, i => i is null || i.{member.Name} is not null)",
							_ => $"v => v is null || global::System.Linq.Enumerable.All(v, i => i is null || i.{member.Name} is not null)",
						};
						result.Entries.Add(
							new AnnotationEntry(
								Unique(names, path + member.Name + "Required"),
								$"global::Nullean.Entities.Constraints<{typeArgDisplay}>.Always(x => {access}, {predicate}, {Quote($"The {memberDisplay} field is required.")}).AsPrerequisite()"
							)
						);
					}
					if (
						depth < MaxNestedDepth && IsStored(member) && HeldType(member.Type) is { } inner && shape == Shape.Single && inner.Shape == Shape.Single
					)
					{
						// a nested object inside a nested object: reachable through the same null-safe path
						Walk(
							inner.Element,
							Shape.Single,
							path + member.Name,
							access + "?." + member.Name,
							$"{displayPath}.{member.Name}",
							depth + 1,
							new System.Collections.Generic.HashSet<ISymbol>(seen, SymbolEqualityComparer.Default)
						);
					}
				}
			}
		}
	}

	// A member the object keeps, not a view computed from others: a view holds the same objects as the member it is computed from, so looking into it too
	// would report one hole twice (a catalog's Products, and its PublicReferenceProducts projection).
	internal static bool IsStored(IPropertySymbol property)
	{
		var syntax = property.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<PropertyDeclarationSyntax>().FirstOrDefault();
		if (syntax is null)
		{
			// from metadata: an auto property has a backing field
			return property.ContainingType.GetMembers().OfType<IFieldSymbol>().Any(f => SymbolEqualityComparer.Default.Equals(f.AssociatedSymbol, property));
		}
		// an expression body, or an accessor with a body (including one using `field`), computes the value
		return syntax.ExpressionBody is null && syntax.AccessorList is { } accessors && accessors.Accessors.All(
			a => a.Body is null && a.ExpressionBody is null
		);
	}

	private enum Shape
	{
		Single,
		Items,
		DictionaryValues,
	}

	private sealed record Held(INamedTypeSymbol Element, Shape Shape);

	// The type a member holds, when it is one of ours to look into: a class or record that is not part of the framework, directly, or as the items of a
	// list or the values of a dictionary. Strings, enums, structs and framework types hold nothing a rule of ours is about.
	private static Held? HeldType(ITypeSymbol type)
	{
		if (type is not INamedTypeSymbol named || named.IsValueType)
		{
			return null;
		}
		if (named.SpecialType == SpecialType.System_String || named.TypeKind == TypeKind.Enum || (named.TypeKind == TypeKind.Interface && !IsCollection(named)))
		{
			return null;
		}
		var dictionary = named
			.AllInterfaces
			.Concat([named])
			.FirstOrDefault(
				i =>
					i.OriginalDefinition.ToDisplayString() is "System.Collections.Generic.IReadOnlyDictionary<TKey, TValue>" or "System.Collections.Generic.IDictionary<TKey, TValue>"
			);
		if (dictionary is not null)
		{
			return dictionary.TypeArguments[1] is INamedTypeSymbol value && IsOurs(value) ? new Held(value, Shape.DictionaryValues) : null;
		}
		var items = named
			.AllInterfaces
			.Concat([named])
			.FirstOrDefault(i => i.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IEnumerable<T>");
		if (items is not null)
		{
			return items.TypeArguments[0] is INamedTypeSymbol element && IsOurs(element) ? new Held(element, Shape.Items) : null;
		}
		return IsOurs(named) ? new Held(named, Shape.Single) : null;
	}

	private static bool IsCollection(INamedTypeSymbol type) =>
		type.AllInterfaces.Concat([type]).Any(i => i.OriginalDefinition.ToDisplayString() == "System.Collections.Generic.IEnumerable<T>");

	private static bool IsOurs(INamedTypeSymbol type)
	{
		if (type.TypeKind != TypeKind.Class || type.IsAbstract || type.SpecialType != SpecialType.None)
		{
			return false;
		}
		var ns = type.ContainingNamespace?.ToDisplayString() ?? "";
		return ns != "System" && !ns.StartsWith("System.", StringComparison.Ordinal) && !ns.StartsWith("Microsoft.", StringComparison.Ordinal) &&
			!IsCollection(type);
	}

	// A non-nullable reference member that must be set: declared `required`, or a get-only auto property (only a constructor can set it).
	private static bool MustBeSet(IPropertySymbol property)
	{
		if (!property.Type.IsReferenceType || property.Type.NullableAnnotation == NullableAnnotation.Annotated)
		{
			return false;
		}
		if (property.IsRequired)
		{
			return true;
		}
		if (property.SetMethod is not null || property.IsAbstract)
		{
			return false;
		}
		var syntax = property.DeclaringSyntaxReferences.Select(r => r.GetSyntax()).OfType<PropertyDeclarationSyntax>().FirstOrDefault();
		if (syntax is null || syntax.ExpressionBody is not null || syntax.Initializer is not null || syntax.AccessorList is null)
		{
			return false;
		}
		var accessors = syntax.AccessorList.Accessors;
		return accessors.Count == 1 && accessors[0].IsKind(SyntaxKind.GetAccessorDeclaration) && accessors[0].Body is null &&
			accessors[0].ExpressionBody is null;
	}

	// Select is the lambda that picks the value (the property, or the whole object for a rule about two members); Message is the argument text that gives the message.
	private sealed record Built(string Suffix, string Predicate, string Message, string Select, string? Member = null);

	// The constructor whose parameters are the properties: a record's or class's primary constructor, or (from metadata) the one with the most parameters that all match.
	private static System.Collections.Generic.Dictionary<string, IParameterSymbol> PrimaryConstructorParameters(INamedTypeSymbol type)
	{
		var properties = new System.Collections.Generic.HashSet<string>(
			type.GetMembers().OfType<IPropertySymbol>().Select(p => p.Name),
			StringComparer.OrdinalIgnoreCase
		);
		var best = type
			.InstanceConstructors
			.Where(c => c.Parameters.Length > 0 && c.Parameters.All(p => properties.Contains(p.Name)))
			.OrderByDescending(c => c.Parameters.Length)
			.FirstOrDefault();
		var map = new System.Collections.Generic.Dictionary<string, IParameterSymbol>(StringComparer.OrdinalIgnoreCase);
		if (best is not null)
		{
			foreach (var p in best.Parameters)
			{
				map[p.Name] = p;
			}
		}
		return map;
	}

	private static bool IsValidationAttribute(INamedTypeSymbol? type)
	{
		for (var t = type; t is not null; t = t.BaseType)
		{
			if (t.ToDisplayString() == Ns + "ValidationAttribute")
			{
				return true;
			}
		}
		return false;
	}

	private static string Unique(System.Collections.Generic.HashSet<string> taken, string name)
	{
		var candidate = name;
		for (var i = 1; !taken.Add(candidate); i++)
		{
			candidate = i == 1 ? name + "Annotation" : name + "Annotation" + i.ToString(CultureInfo.InvariantCulture);
		}
		return candidate;
	}

	private static string? Named(AttributeData a, string name) =>
		a.NamedArguments.Where(n => n.Key == name).Select(n => n.Value.Value as string).FirstOrDefault();

	private static ITypeSymbol? NamedType(AttributeData a, string name) =>
		a.NamedArguments.Where(n => n.Key == name).Select(n => n.Value.Value as ITypeSymbol).FirstOrDefault();

	private static bool NamedBool(AttributeData a, string name) => a.NamedArguments.Any(n => n.Key == name && n.Value.Value is true);

	// What a property's annotations are read against: its name as the user sees it, where a resource-backed message or name is read from, and where a problem is reported.
	private sealed class Context
	{
		private readonly IPropertySymbol _property;
		private readonly IAssemblySymbol _from;
		private readonly System.Collections.Generic.List<AnnotationProblem> _problems;

		public Context(
			IPropertySymbol property,
			System.Collections.Generic.List<AttributeData> attributes,
			IAssemblySymbol from,
			INamedTypeSymbol owner,
			System.Collections.Generic.List<AnnotationProblem> problems
		)
		{
			_property = property;
			_from = from;
			_problems = problems;
			Owner = owner;
			var display = attributes.FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == Ns + "DisplayAttribute");
			DisplayText = property.Name;
			if (display is null)
			{
				return;
			}
			if (NamedType(display, "ResourceType") is { } resource)
			{
				string? problem = null;
				var key = Named(display, "Name");
				if (key is null)
				{
					Problem(display, "Name", "[Display] names a ResourceType but no Name");
				}
				else if (ResourceProperty(resource, key, from, out problem) is { } expression)
				{
					DisplayExpression = expression;
					DisplayText = key;
				}
				else
				{
					Problem(display, "Name", problem!);
				}
			}
			else if (Named(display, "Name") is { } name)
			{
				DisplayText = name;
			}
		}

		public IPropertySymbol Property => _property;

		public INamedTypeSymbol Owner { get; }

		public string DisplayText { get; }

		// the C# that reads the display name when a message is built, when it comes from a resource
		public string? DisplayExpression { get; }

		public void Problem(AttributeData attribute, string what, string reason) =>
			_problems.Add(
				new AnnotationProblem(
					_property.Name,
					attribute.AttributeClass?.Name ?? "",
					$"{what}: {reason}",
					_property.Locations.FirstOrDefault() ?? Location.None
				)
			);

		/// <summary>
		/// The argument text that gives a rule its message: a string literal when everything in it is known now, otherwise a <c>describe</c> that formats the message when the rule
		/// is violated. <paramref name="template"/> is the attribute's default text; the attribute's own ErrorMessage replaces it, and so do its resource properties.
		/// <c>{0}</c> is the display name and <c>{1}</c>, <c>{2}</c> are <paramref name="args"/>.
		/// </summary>
		public string Message(AttributeData? attribute, string template, params string[] args)
		{
			string? templateExpression = null;
			if (attribute is not null)
			{
				var custom = Named(attribute, "ErrorMessage");
				var resourceType = NamedType(attribute, "ErrorMessageResourceType");
				var resourceName = Named(attribute, "ErrorMessageResourceName");
				if (resourceType is not null || resourceName is not null)
				{
					if (resourceType is null || resourceName is null)
					{
						Problem(attribute, "ErrorMessageResourceType and ErrorMessageResourceName", "both must be set");
					}
					else if (custom is not null)
					{
						Problem(
							attribute,
							"ErrorMessage",
							"is set together with ErrorMessageResourceType, which DataAnnotations rejects; ErrorMessage is used"
						);
					}
					else if (ResourceProperty(resourceType, resourceName, _from, out var problem) is { } expression)
					{
						templateExpression = expression;
					}
					else
					{
						Problem(attribute, "ErrorMessageResourceName", problem!);
					}
				}
				if (templateExpression is null && custom is not null)
				{
					template = custom;
				}
			}
			if (templateExpression is null && DisplayExpression is null)
			{
				return Quote(AnnotationMessage.Format(CultureInfo.InvariantCulture, template, [DisplayText, .. args]));
			}
			var formatArgs = string.Join(", ", new[] { DisplayExpression ?? Quote(DisplayText) }.Concat(args.Select(Quote)));
			return $"describe: _ => global::Nullean.Entities.AnnotationMessage.Format({templateExpression ?? Quote(template)}, {formatArgs})";
		}
	}

	// "global::Sample.Resources.Required" when the generated code can read that static string property, otherwise null and the reason.
	private static string? ResourceProperty(ITypeSymbol type, string name, IAssemblySymbol from, out string? problem)
	{
		problem = null;
		if (type is not INamedTypeSymbol named)
		{
			problem = $"'{type.ToDisplayString()}' is not a type the generated code can read";
			return null;
		}
		for (var t = named; t is not null; t = t.ContainingType)
		{
			if (!Accessible(t.DeclaredAccessibility, t.ContainingAssembly, from))
			{
				problem = $"'{named.ToDisplayString()}' is not accessible from the code the generator writes";
				return null;
			}
		}
		var property = named
			.GetMembers(name)
			.OfType<IPropertySymbol>()
			.FirstOrDefault(p => p.IsStatic && p.Type.SpecialType == SpecialType.System_String && p.GetMethod is not null);
		if (property is null)
		{
			problem = $"'{named.ToDisplayString()}' has no static string property '{name}'";
			return null;
		}
		if (!Accessible(property.GetMethod!.DeclaredAccessibility, named.ContainingAssembly, from))
		{
			problem = $"'{named.ToDisplayString()}.{name}' is not accessible from the code the generator writes";
			return null;
		}
		return named.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat) + "." + name;
	}

	private static bool Accessible(Accessibility accessibility, IAssemblySymbol? declaredIn, IAssemblySymbol from) =>
		accessibility == Accessibility.Public ||
			(accessibility is Accessibility.Internal or Accessibility.ProtectedOrInternal && SymbolEqualityComparer.Default.Equals(declaredIn, from));

	private static string DisplayOf(IPropertySymbol property)
	{
		var display = property.GetAttributes().FirstOrDefault(a => a.AttributeClass?.ToDisplayString() == Ns + "DisplayAttribute");
		return display is not null && NamedType(display, "ResourceType") is null && Named(display, "Name") is { } name ? name : property.Name;
	}

	private static string Select(IPropertySymbol p) => "x => x." + p.Name;

	// ── [Required]

	private static Built? Required(Context c, AttributeData a)
	{
		var type = c.Property.Type;
		var message = c.Message(a, "The {0} field is required.");
		if (type.SpecialType == SpecialType.System_String)
		{
			var allowEmpty = NamedBool(a, "AllowEmptyStrings");
			return new Built("Required", allowEmpty ? "v => v is not null" : "v => !string.IsNullOrWhiteSpace(v)", message, Select(c.Property));
		}
		if (type.IsValueType)
		{
			return type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T }
				? new Built("Required", "v => v.HasValue", message, Select(c.Property))
				: null;
		}
		return new Built("Required", "v => v is not null", message, Select(c.Property));
	}

	// ── [Range]

	private static Built? Range(Context c, AttributeData a)
	{
		var (underlying, nullable) = Underlying(c.Property.Type);
		var floating = underlying.SpecialType is SpecialType.System_Double or SpecialType.System_Single;
		var integral =
			underlying.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Int16 or SpecialType.System_Byte or SpecialType.System_SByte or SpecialType.System_UInt16 or SpecialType.System_UInt32 or SpecialType.System_UInt64 or SpecialType.System_Decimal;
		if (
			(!floating && !integral) || a.ConstructorArguments.Length != 2 || a.ConstructorArguments[0].Value is null || a.ConstructorArguments[1].Value is null
		)
		{
			return null;
		}
		if (a.ConstructorArguments[0].Value is string || a.ConstructorArguments[0].Type?.ToDisplayString() == "System.Type")
		{
			return null;
		}
		string? min;
		string? max;
		try
		{
			min = Literal(a.ConstructorArguments[0].Value!, floating);
			max = Literal(a.ConstructorArguments[1].Value!, floating);
		}
		catch (OverflowException)
		{
			return null;
		}
		var cast = floating ? "double" : "decimal";
		var lower = NamedBool(a, "MinimumIsExclusive") ? ">" : ">=";
		var upper = NamedBool(a, "MaximumIsExclusive") ? "<" : "<=";
		var value = nullable ? "n" : "v";
		var test = $"({cast}){value} {lower} {min} && ({cast}){value} {upper} {max}";
		var predicate = nullable ? $"v => v is not {{ }} n || ({test})" : $"v => {test}";
		var shownMin = Convert.ToString(a.ConstructorArguments[0].Value, CultureInfo.InvariantCulture);
		var shownMax = Convert.ToString(a.ConstructorArguments[1].Value, CultureInfo.InvariantCulture);
		return new Built("Range", predicate, c.Message(a, "The field {0} must be between {1} and {2}.", shownMin, shownMax), Select(c.Property));
	}

	private static string Literal(object value, bool floating)
	{
		if (!floating)
		{
			return Convert.ToDecimal(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture) + "m";
		}
		var number = Convert.ToDouble(value, CultureInfo.InvariantCulture);
		if (double.IsNaN(number) || double.IsInfinity(number))
		{
			throw new OverflowException();
		}
		var text = number.ToString("R", CultureInfo.InvariantCulture);
		return text.IndexOfAny(['.', 'E', 'e']) < 0 ? text + "d" : text;
	}

	private static (ITypeSymbol Type, bool Nullable) Underlying(ITypeSymbol type) =>
		type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } named ? (named.TypeArguments[0], true) : (type, false);

	// ── [StringLength], [MaxLength], [MinLength], [Length]

	private static Built? StringLength(Context c, AttributeData a)
	{
		if (c.Property.Type.SpecialType != SpecialType.System_String || a.ConstructorArguments.Length != 1 || a.ConstructorArguments[0].Value is not int max)
		{
			return null;
		}
		var min = a.NamedArguments.Where(n => n.Key == "MinimumLength").Select(n => n.Value.Value is int i ? i : 0).FirstOrDefault();
		var test = min > 0 ? $"v.Length >= {min} && v.Length <= {max}" : $"v.Length <= {max}";
		var invariant = CultureInfo.InvariantCulture;
		var template = min > 0
			? "The field {0} must be a string with a minimum length of {2} and a maximum length of {1}."
			: "The field {0} must be a string with a maximum length of {1}.";
		return new Built(
			"StringLength",
			$"v => v is null || ({test})",
			c.Message(a, template, max.ToString(invariant), min.ToString(invariant)),
			Select(c.Property)
		);
	}

	private static Built? MaxMin(Context c, AttributeData a, bool max)
	{
		if (
			c.Property.Type.SpecialType != SpecialType.System_String || a.ConstructorArguments.Length != 1 ||
			a.ConstructorArguments[0].Value is not int n || n < 0
		)
		{
			return null;
		}
		var shown = n.ToString(CultureInfo.InvariantCulture);
		return max
			? new Built(
				"MaxLength",
				$"v => v is null || v.Length <= {n}",
				c.Message(a, "The field {0} must be a string or array type with a maximum length of '{1}'.", shown),
				Select(c.Property)
			)
			: new Built(
				"MinLength",
				$"v => v is null || v.Length >= {n}",
				c.Message(a, "The field {0} must be a string or array type with a minimum length of '{1}'.", shown),
				Select(c.Property)
			);
	}

	// [Length(min, max)] counts a string's characters or a collection's items. The BCL attribute reads a collection's Count by reflection, so this reads it where the type declares it.
	private static Built? Length(Context c, AttributeData a)
	{
		if (
			a.ConstructorArguments.Length != 2 || a.ConstructorArguments[0].Value is not int min || a.ConstructorArguments[1].Value is not int max || min <
				0 || max < min
		)
		{
			return null;
		}
		var type = c.Property.Type;
		var count = type.SpecialType == SpecialType.System_String || type is IArrayTypeSymbol ? "Length" : CountMember(type);
		if (count is null)
		{
			return null;
		}
		var invariant = CultureInfo.InvariantCulture;
		return new Built(
			"Length",
			$"v => v is null || (v.{count} >= {min} && v.{count} <= {max})",
			c.Message(
				a,
				"The field {0} must be a string or collection type with a minimum length of '{1}' and maximum length of '{2}'.",
				min.ToString(invariant),
				max.ToString(invariant)
			),
			Select(c.Property)
		);
	}

	private static string? CountMember(ITypeSymbol type)
	{
		if (type.IsValueType)
		{
			return null;
		}
		var holders = new[] { type }.Concat(type.AllInterfaces);
		return holders.Any(
			h => h
				.GetMembers("Count")
				.OfType<IPropertySymbol>()
				.Any(p => !p.IsStatic && p.Type.SpecialType == SpecialType.System_Int32 && p.DeclaredAccessibility == Accessibility.Public)
		) ? "Count" : null;
	}

	// ── [RegularExpression]: the whole string must match, and an empty string passes (it is [Required]'s business)

	private static Built? Pattern(Context c, AttributeData a, System.Collections.Generic.List<string> fields)
	{
		var p = c.Property;
		if (p.Type.SpecialType != SpecialType.System_String || a.ConstructorArguments.Length != 1 || a.ConstructorArguments[0].Value is not string pattern)
		{
			return null;
		}
		var timeout = a.NamedArguments.Where(n => n.Key == "MatchTimeoutInMilliseconds").Select(n => n.Value.Value is int i ? i : 0).FirstOrDefault();
		var field = "__annotation_" + p.Name + "_Pattern";
		var args = timeout > 0
			? $"{Quote(pattern)}, global::System.Text.RegularExpressions.RegexOptions.None, global::System.TimeSpan.FromMilliseconds({timeout})"
			: Quote(pattern);
		fields.Add($"private static readonly global::System.Text.RegularExpressions.Regex {field} = new({args});");
		return new Built(
			"Pattern",
			$"v => v is null || v.Length == 0 || {field}.Match(v) is {{ Success: true, Index: 0 }} m && m.Length == v.Length",
			c.Message(a, "The field {0} must match the regular expression '{1}'.", pattern),
			Select(p)
		);
	}

	// ── [EmailAddress], [Url], [Phone], [Base64String], [CreditCard]: a string, and a call to the check of the same name in Nullean.Entities.AnnotationChecks

	private static Built? Text(Context c, AttributeData a, string suffix, string check, string template) =>
		c.Property.Type.SpecialType != SpecialType.System_String
			? null
			: new Built(suffix, $"v => global::Nullean.Entities.AnnotationChecks.{check}(v)", c.Message(a, template), Select(c.Property));

	// ── [FileExtensions]: the extensions are written with their dot and in lower case, the way the attribute reads them

	private static Built? FileExtensions(Context c, AttributeData a, System.Collections.Generic.List<string> fields)
	{
		if (c.Property.Type.SpecialType != SpecialType.System_String)
		{
			return null;
		}
		var configured = Named(a, "Extensions") ?? "png,jpg,jpeg,gif";
		var extensions = configured.Replace(" ", "").Replace(".", "").ToLowerInvariant().Split(',').Select(e => "." + e).ToArray();
		var field = "__annotation_" + c.Property.Name + "_Extensions";
		fields.Add($"private static readonly string[] {field} = [{string.Join(", ", extensions.Select(Quote))}];");
		return new Built(
			"FileExtensions",
			$"v => global::Nullean.Entities.AnnotationChecks.HasExtension(v, {field})",
			c.Message(a, "The {0} field only accepts files with the following extensions: {1}", string.Join(", ", extensions)),
			Select(c.Property)
		);
	}

	// ── [AllowedValues] and [DeniedValues]: the values are compared the way object.Equals compares them, so an int is not a long

	private static Built? Values(Context c, AttributeData a, bool allowed, System.Collections.Generic.List<string> fields)
	{
		if (a.ConstructorArguments.Length != 1 || a.ConstructorArguments[0].Kind != TypedConstantKind.Array || a.ConstructorArguments[0].IsNull)
		{
			return null;
		}
		var literals = new System.Collections.Generic.List<string>();
		foreach (var value in a.ConstructorArguments[0].Values)
		{
			if (ObjectLiteral(value) is not { } literal)
			{
				return null;
			}
			literals.Add(literal);
		}
		var kind = allowed ? "Allowed" : "Denied";
		var field = "__annotation_" + c.Property.Name + "_" + kind;
		fields.Add($"private static readonly object?[] {field} = [{string.Join(", ", literals)}];");
		var test = $"global::Nullean.Entities.AnnotationChecks.IsAllowed((object?)v, {field})";
		return new Built(
			kind + "Values",
			allowed ? $"v => {test}" : $"v => !{test}",
			c.Message(
				a,
				allowed
					? "The {0} field does not equal any of the values specified in AllowedValuesAttribute."
					: "The {0} field equals one of the values specified in DeniedValuesAttribute."
			),
			Select(c.Property)
		);
	}

	// A constant of an attribute argument as an expression of its own type, boxed: the type matters to object.Equals. Null when it cannot be written out.
	private static string? ObjectLiteral(TypedConstant value)
	{
		if (value.IsNull)
		{
			return "null";
		}
		if (value.Kind == TypedConstantKind.Type)
		{
			return value.Value is ITypeSymbol t ? $"typeof({t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})" : null;
		}
		if (value.Kind == TypedConstantKind.Enum)
		{
			return value.Type is { } e && value.Value is { } n
				? $"(object)unchecked(({e.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)}){Convert.ToString(n, CultureInfo.InvariantCulture)})"
				: null;
		}
		if (value.Kind != TypedConstantKind.Primitive || value.Value is null)
		{
			return null;
		}
		var invariant = CultureInfo.InvariantCulture;
		return value.Value switch
		{
			string text => $"(object){Quote(text)}",
			bool flag => flag ? "(object)true" : "(object)false",
			char ch => $"(object)(char){(int)ch}",
			int i => $"(object)(int){i.ToString(invariant)}",
			long l => $"(object)(long){l.ToString(invariant)}L",
			short sh => $"(object)(short){sh.ToString(invariant)}",
			sbyte sb => $"(object)(sbyte){sb.ToString(invariant)}",
			byte b => $"(object)(byte){b.ToString(invariant)}",
			ushort us => $"(object)(ushort){us.ToString(invariant)}",
			uint ui => $"(object)(uint){ui.ToString(invariant)}U",
			ulong ul => $"(object)(ulong){ul.ToString(invariant)}UL",
			double d when !double.IsNaN(d) && !double.IsInfinity(d) =>
				$"(object)(double){d.ToString("R", invariant)}{(d.ToString("R", invariant).IndexOfAny(['.', 'E', 'e']) < 0 ? "d" : "")}",
			float f when !float.IsNaN(f) && !float.IsInfinity(f) => $"(object)(float){f.ToString("R", invariant)}f",
			_ => null,
		};
	}

	// ── [Compare]: the other property, read where the type declares it (the BCL attribute reads it by reflection). Unlike the others, null does not pass: it must equal the other value.

	private static Built? Compare(Context c, AttributeData a)
	{
		if (a.ConstructorArguments.Length != 1 || a.ConstructorArguments[0].Value is not string otherName)
		{
			return null;
		}
		IPropertySymbol? other = null;
		for (var t = c.Owner; t is not null && other is null; t = t.BaseType)
		{
			other = t
				.GetMembers(otherName)
				.OfType<IPropertySymbol>()
				.FirstOrDefault(p => !p.IsStatic && !p.IsIndexer && p.GetMethod is not null && p.DeclaredAccessibility == Accessibility.Public);
		}
		if (other is null)
		{
			return null;
		}
		return new Built(
			"Compare",
			$"x => global::System.Object.Equals((object?)x.{c.Property.Name}, (object?)x.{other.Name})",
			c.Message(a, "'{0}' and '{1}' do not match.", DisplayOf(other)),
			"x => x",
			c.Property.Name
		);
	}

	// ── [EnumDataType]: a string that names a member of the enum, a number the enum defines, or a value of the enum itself

	private static Built? EnumDataType(Context c, AttributeData a)
	{
		if (a.ConstructorArguments.Length != 1 || a.ConstructorArguments[0].Value is not INamedTypeSymbol { TypeKind: TypeKind.Enum } enumType)
		{
			return null;
		}
		var e = enumType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
		var (underlying, nullable) = Underlying(c.Property.Type);
		string? predicate = null;
		if (underlying.SpecialType == SpecialType.System_String)
		{
			predicate = $"v => global::Nullean.Entities.AnnotationChecks.IsEnumValue<{e}>(v)";
		}
		else if (SymbolEqualityComparer.Default.Equals(underlying, enumType))
		{
			predicate = nullable ? "v => v is not { } n || global::System.Enum.IsDefined(n)" : "v => global::System.Enum.IsDefined(v)";
		}
		else if (
			underlying.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Int16 or SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_UInt16 or SpecialType.System_UInt32
		)
		{
			predicate = nullable
				? $"v => v is not {{ }} n || global::Nullean.Entities.AnnotationChecks.IsEnumValue<{e}>((long)n)"
				: $"v => global::Nullean.Entities.AnnotationChecks.IsEnumValue<{e}>((long)v)";
		}
		return predicate is null ? null : new Built("EnumDataType", predicate, c.Message(a, "The field {0} is invalid."), Select(c.Property));
	}

	public static string Quote(string value)
	{
		var sb = new StringBuilder("\"");
		foreach (var c in value)
		{
			switch (c)
			{
				case '\\':
					sb.Append("\\\\");
					break;
				case '"':
					sb.Append("\\\"");
					break;
				case '\n':
					sb.Append("\\n");
					break;
				case '\r':
					sb.Append("\\r");
					break;
				case '\t':
					sb.Append("\\t");
					break;
				case '\0':
					sb.Append("\\0");
					break;
				default:
					if (char.IsControl(c) || (int)c is 0x2028 or 0x2029)
					{
						sb.Append("\\u").Append(((int)c).ToString("X4", CultureInfo.InvariantCulture));
					}
					else
					{
						sb.Append(c);
					}
					break;
			}
		}
		return sb.Append('"').ToString();
	}
}

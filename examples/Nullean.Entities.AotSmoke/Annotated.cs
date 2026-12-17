using System.ComponentModel.DataAnnotations;

namespace Nullean.Entities.AotSmoke;

public enum Plan
{
	Free = 1,
	Pro = 2,
}

// the message texts of a resource class: a plain static string property, read when the message is built
internal static class Texts
{
	public static string NameRequired => "{0} is required.";
}

// DataAnnotations the generator turns into rules: plain C#, so they survive NativeAOT. The BCL's [Length] and [Compare] constructors are marked RequiresUnreferencedCode, so
// declaring them raises IL2026 at the attribute (nothing calls them: the generated rule does not). The pragmas below say so.
#pragma warning disable IL2026
[Constraints]
public sealed partial class Signup
{
	[Required(ErrorMessageResourceType = typeof(Texts), ErrorMessageResourceName = nameof(Texts.NameRequired)), Display(Name = "Full name")]
	public string? Name { get; init; }

	[EmailAddress]
	public string? Email { get; init; }

	[Url]
	public string? Site { get; init; }

	[Length(2, 5)]
	public string? Code { get; init; }

	[AllowedValues("red", "green")]
	public string? Colour { get; init; }

	[EnumDataType(typeof(Plan))]
	public string? Plan { get; init; }

	[Compare(nameof(Email))]
	public string? EmailAgain { get; init; }

	[Range(0, 10, ErrorMessage = "{0} must be between {1} and {2}.")]
	public int Score { get; init; }
}
#pragma warning restore IL2026

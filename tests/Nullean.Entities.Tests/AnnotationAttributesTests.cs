// The generated rule for each DataAnnotations attribute is held to the attribute itself: over a corpus of values, the set and System.ComponentModel.DataAnnotations.Validator
// report the same members with the same messages. The attribute is the reference, so the cases the corpus holds (null, empty, whitespace, the near misses) settle what
// "the meaning of the BCL attribute" is, rather than a reading of its documentation.

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using AwesomeAssertions;

namespace Nullean.Entities.Tests;

[Constraints]
public sealed partial class EmailValue
{
	[EmailAddress]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class UrlValue
{
	[Url]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class PhoneValue
{
	[Phone]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class Base64Value
{
	[Base64String]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class CardValue
{
	[CreditCard]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class FileValue
{
	[FileExtensions]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class PicturesValue
{
	[FileExtensions(Extensions = "PNG, .Webp")]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class LengthValue
{
	[Length(2, 5)]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class LengthItems
{
	[Length(1, 2)]
	public List<int>? V { get; init; }

	[Length(1, 2)]
	public string[]? W { get; init; }
}

[Constraints]
public sealed partial class AllowedValue
{
	[AllowedValues("red", "green", null)]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class DeniedValue
{
	[DeniedValues("admin", "root")]
	public string? V { get; init; }
}

[Constraints]
public sealed partial class AllowedNumber
{
	[AllowedValues(1, 2, 3)]
	public int V { get; init; }

	// ints are never longs: nothing equals them, as the attribute sees it
	[AllowedValues(1, 2)]
	public long W { get; init; }

	[AllowedValues(PartColour.Red)]
	public PartColour C { get; init; }
}

public enum PartColour
{
	Red = 1,
	Green = 2,
}

[Constraints]
public sealed partial class EnumValues
{
	[EnumDataType(typeof(PartColour))]
	public string? S { get; init; }

	[EnumDataType(typeof(PartColour))]
	public int N { get; init; }

	[EnumDataType(typeof(PartColour))]
	public PartColour C { get; init; }

	[EnumDataType(typeof(PartColour))]
	public PartColour? Maybe { get; init; }
}

[Constraints]
public sealed partial class Passwords
{
	[Display(Name = "Choose a password")]
	public string? Password { get; init; }

	[Compare(nameof(Password))]
	public string? Again { get; init; }
}

[Constraints]
public sealed partial class Named
{
	[Required, Display(Name = "Full name")]
	public string? Name { get; init; }

	[Range(0, 10), Display(Name = "Score out of ten")]
	public int Score { get; init; }
}

// every message written the DataAnnotations way, with the placeholders each attribute fills
[Constraints]
public sealed partial class Messages
{
	[Range(0, 10, ErrorMessage = "{0} must be between {1} and {2}.")]
	public int Score { get; init; }

	[StringLength(5, MinimumLength = 2, ErrorMessage = "{0}: at most {1}, at least {2}.")]
	public string Code { get; init; } = "ab";

	[MaxLength(3, ErrorMessage = "{0} is longer than {1}.")]
	public string? Max { get; init; }

	[MinLength(3, ErrorMessage = "{0} is shorter than {1}.")]
	public string? Min { get; init; }

	[RegularExpression("^[a-z]+$", ErrorMessage = "{0} does not match {1}.")]
	public string? Pattern { get; init; }

	[Length(2, 3, ErrorMessage = "{0} needs {1} to {2} items.")]
	public string? Len { get; init; }

	[Compare(nameof(Other), ErrorMessage = "{0} differs from {1}. {{literal}}")]
	public string? Same { get; init; }

	[Display(Name = "The other one")]
	public string? Other { get; init; }

	[FileExtensions(Extensions = "png,gif", ErrorMessage = "{0} only takes {1}.")]
	public string? File { get; init; }

	[EmailAddress(ErrorMessage = "{0} is not mail.")]
	public string? Mail { get; init; }
}

internal static class PartTexts
{
	public static string Required => CultureInfo.CurrentUICulture.Name == "nl" ? "{0} is verplicht." : "{0} is required.";

	public static string Title => CultureInfo.CurrentUICulture.Name == "nl" ? "Naam" : "Name";
}

[Constraints]
public sealed partial class Localised
{
	[Required(ErrorMessageResourceType = typeof(PartTexts), ErrorMessageResourceName = nameof(PartTexts.Required))]
	[Display(ResourceType = typeof(PartTexts), Name = nameof(PartTexts.Title))]
	public string? Name { get; init; }
}

public class AnnotationAttributesTests
{
	// what the set reports and what Validator reports, as (member, message)
	private static void Agree<T>(ConstraintSet<T> set, T value, string? note = null) where T : notnull
	{
		var results = new List<ValidationResult>();
		_ = Validator.TryValidateObject(value, new ValidationContext(value), results, validateAllProperties: true);
		var expected = results
			.SelectMany(r => r.MemberNames.DefaultIfEmpty("").Select(m => (m, r.ErrorMessage)))
			.OrderBy(x => x.m, StringComparer.Ordinal)
			.ToList();
		var actual = set.Validate(value).Select(v => (v.Member ?? "", (string?)v.Message)).OrderBy(x => x.Item1, StringComparer.Ordinal).ToList();

		actual.Should().Equal(expected, $"{typeof(T).Name} {note}: {System.Text.Json.JsonSerializer.Serialize(value)}");
	}

	private static readonly string?[] Strings =
	[
		null,
		"",
		" ",
		"\t",
		"a",
		"ab",
		"abc",
		"abcde",
		"abcdef",
		"red",
		"Red",
		"green",
		"purple",
		"admin",
		"ADMIN",
		"user",
		"Green",
		"1",
		"7",
		"Red,Green",
		"a@b",
		"a@b.c",
		"@b.c",
		"a@",
		"a@@b.c",
		"@",
		"not-an-email",
		"plain text with spaces",
		"a b@c.d",
		"http://x",
		"HTTP://X",
		"https://example.com/a?b=1",
		"ftp://h",
		"ftp:/x",
		"javascript:alert(1)",
		"mailto:a@b.c",
		"example.com",
		"http:/x",
		"555-0100",
		"+1 (555) 010-0100",
		"+44 20 7946 0958",
		"abc123",
		"123abc",
		"555 0100 ext. 12",
		"555 0100 x12",
		"555-0100 ext 7",
		"555 ext",
		"x12",
		"()",
		"--",
		"+",
		"12 ",
		" 12",
		"1.2",
		"aGVsbG8=",
		"aGVsbG8",
		"aGVs bG8=",
		"aGVs\nbG8=",
		"!!not base64!!",
		"====",
		"YQ==",
		"YQ=",
		"YQ",
		"Y",
		"4111111111111111",
		"4111 1111 1111 1111",
		"4111-1111-1111-1111",
		"4111111111111112",
		"0",
		"00",
		"79927398713",
		"4111111111111111a",
		"a.png",
		"A.PNG",
		"a.jpeg",
		"a.jpg",
		"a.gif",
		"a.webp",
		"a.WEBP",
		"a.exe",
		"noext",
		"dir.png/x",
		"a.png ",
		".png",
		"png",
		"a.",
		"dir/a.png",
		"a\\b.png"
	];

	[Test]
	public void EmailAddress_agrees_with_the_attribute()
	{
		foreach (var s in Strings)
		{
			Agree(EmailValue.Constraints, new EmailValue { V = s });
		}
	}

	[Test]
	public void Url_agrees_with_the_attribute()
	{
		foreach (var s in Strings)
		{
			Agree(UrlValue.Constraints, new UrlValue { V = s });
		}
	}

	[Test]
	public void Phone_agrees_with_the_attribute()
	{
		foreach (var s in Strings)
		{
			Agree(PhoneValue.Constraints, new PhoneValue { V = s });
		}
	}

	[Test]
	public void Base64String_agrees_with_the_attribute()
	{
		foreach (var s in Strings)
		{
			Agree(Base64Value.Constraints, new Base64Value { V = s });
		}
	}

	[Test]
	public void CreditCard_agrees_with_the_attribute()
	{
		foreach (var s in Strings)
		{
			Agree(CardValue.Constraints, new CardValue { V = s });
		}
	}

	[Test]
	public void FileExtensions_agrees_with_the_attribute_with_its_defaults_and_with_extensions_given()
	{
		foreach (var s in Strings)
		{
			Agree(FileValue.Constraints, new FileValue { V = s });
			Agree(PicturesValue.Constraints, new PicturesValue { V = s });
		}
	}

	[Test]
	public void Length_agrees_with_the_attribute_on_strings_and_collections()
	{
		foreach (var s in Strings)
		{
			Agree(LengthValue.Constraints, new LengthValue { V = s });
		}
		foreach (var n in new[] { 0, 1, 2, 3 })
		{
			Agree(LengthItems.Constraints, new LengthItems { V = [.. Enumerable.Range(0, n)], W = new string[n] });
		}
		Agree(LengthItems.Constraints, new LengthItems());
	}

	[Test]
	public void AllowedValues_and_DeniedValues_agree_with_the_attributes()
	{
		foreach (var s in Strings)
		{
			Agree(AllowedValue.Constraints, new AllowedValue { V = s });
			Agree(DeniedValue.Constraints, new DeniedValue { V = s });
		}
		foreach (var n in new[] { 0, 1, 2, 3, 4 })
		{
			foreach (var colour in new[] { PartColour.Red, PartColour.Green, (PartColour)9 })
			{
				Agree(AllowedNumber.Constraints, new AllowedNumber { V = n, W = n, C = colour });
			}
		}
	}

	[Test]
	public void EnumDataType_agrees_with_the_attribute_for_a_string_a_number_and_the_enum_itself()
	{
		// a number too large for the enum makes the attribute throw an OverflowException, which is no verdict to agree with
		foreach (var s in Strings.Where(s => s is null || s.Length < 10))
		{
			Agree(EnumValues.Constraints, new EnumValues { S = s, C = PartColour.Red });
		}
		foreach (var n in new[] { -1, 0, 1, 2, 3, 7 })
		{
			Agree(EnumValues.Constraints, new EnumValues { N = n, C = (PartColour)n, Maybe = (PartColour)n });
		}
		Agree(EnumValues.Constraints, new EnumValues { C = PartColour.Green, Maybe = null });
	}

	[Test]
	public void Compare_agrees_with_the_attribute_and_null_does_not_pass_it()
	{
		foreach (var a in new string?[] { null, "", "x", "X" })
		{
			foreach (var b in new string?[] { null, "", "x", "X" })
			{
				Agree(Passwords.Constraints, new Passwords { Password = a, Again = b });
			}
		}
	}

	[Test]
	public void Display_names_are_used_for_the_default_messages()
	{
		Agree(Named.Constraints, new Named { Name = "", Score = 99 });
		Named.Constraints.Validate(new Named { Name = "" }).Select(v => v.Message).Should().Contain("The Full name field is required.");
	}

	[Test]
	public void Placeholders_one_and_two_are_filled_as_DataAnnotations_fills_them()
	{
		Agree(
			Messages.Constraints,
			new Messages
			{
				Score = 99,
				Code = "x",
				Max = "toolong",
				Min = "x",
				Pattern = "NO",
				Len = "x",
				Same = "a",
				Other = "b",
				File = "a.exe",
				Mail = "nope",
			}
		);
	}

	[Test]
	public void Placeholders_read_as_the_documented_text()
	{
		var messages = Messages
			.Constraints
			.Validate(new Messages
			{
				Score = 99,
				Code = "x",
				Max = "toolong",
				Min = "x",
				Pattern = "NO",
				Len = "x",
				Same = "a",
				Other = "b",
				File = "a.exe",
				Mail = "nope"
			})
			.ToDictionary(v => v.Member!, v => v.Message);

		messages["Score"].Should().Be("Score must be between 0 and 10.");
		messages["Code"].Should().Be("Code: at most 5, at least 2.");
		messages["Max"].Should().Be("Max is longer than 3.");
		messages["Min"].Should().Be("Min is shorter than 3.");
		messages["Pattern"].Should().Be("Pattern does not match ^[a-z]+$.");
		messages["Len"].Should().Be("Len needs 2 to 3 items.");
		messages["Same"].Should().Be("Same differs from The other one. {literal}");
		messages["File"].Should().Be("File only takes .png, .gif.");
		messages["Mail"].Should().Be("Mail is not mail.");
	}

	[Test]
	public void A_message_from_a_resource_is_read_when_it_is_built_so_it_follows_the_culture_of_the_thread()
	{
		var original = CultureInfo.CurrentUICulture;
		try
		{
			CultureInfo.CurrentUICulture = new CultureInfo("en");
			Agree(Localised.Constraints, new Localised(), "en");
			Localised.Constraints.Validate(new Localised()).Single().Message.Should().Be("Name is required.");

			CultureInfo.CurrentUICulture = new CultureInfo("nl");
			Agree(Localised.Constraints, new Localised(), "nl");
			Localised.Constraints.Validate(new Localised()).Single().Message.Should().Be("Naam is verplicht.");
		}
		finally
		{
			CultureInfo.CurrentUICulture = original;
		}
	}

	[Test]
	public void The_message_helper_keeps_what_it_cannot_fill_and_never_throws()
	{
		AnnotationMessage.Format(CultureInfo.InvariantCulture, "{0}/{1}/{2}/{x}/{", "a", "b").Should().Be("a/b/{2}/{x}/{");
		AnnotationMessage.Format(CultureInfo.InvariantCulture, "{{0}} {0:N1}", 1234.56).Should().Be("{0} 1,234.6");
		AnnotationMessage.Format(CultureInfo.InvariantCulture, "no braces").Should().Be("no braces");
	}
}

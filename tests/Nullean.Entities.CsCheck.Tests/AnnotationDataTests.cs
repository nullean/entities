using System.ComponentModel.DataAnnotations;
using AwesomeAssertions;
using CsCheck;
using Nullean.Entities;
using Nullean.Entities.CsCheck;

namespace Nullean.Entities.CsCheck.Tests;

public enum DataColour
{
	Red = 1,
	Green = 2,
	Blue = 4,
}

// Every built-in attribute the generator turns into a rule, so generated data has to satisfy each one and, when asked, attack it.
[Constraints]
public sealed partial class AnnotatedContact
{
	[EmailAddress]
	public string? Email { get; init; }

	[Url]
	public string? Site { get; init; }

	[Phone]
	public string? Tel { get; init; }

	[Length(2, 5)]
	public string? Len { get; init; }

	[AllowedValues("red", "green")]
	public string? Shade { get; init; }

	[AllowedValues(1, 2, 3)]
	public int Level { get; init; }

	[DeniedValues("admin", "root")]
	public string? Handle { get; init; }

	[DeniedValues(0, 1)]
	public int Slot { get; init; }

	[Base64String]
	public string? Blob { get; init; }

	[CreditCard]
	public string? Card { get; init; }

	[FileExtensions(Extensions = "png,jpg")]
	public string? Picture { get; init; }

	[EnumDataType(typeof(DataColour))]
	public string? ColourName { get; init; }

	[EnumDataType(typeof(DataColour))]
	public int ColourNumber { get; init; }

	[EnumDataType(typeof(DataColour))]
	public DataColour Colour { get; init; }

	public string? Password { get; init; }

	[Compare(nameof(Password))]
	public string? PasswordAgain { get; init; }
}

public class AnnotationDataTests
{
	private static List<AnnotatedContact> Draw(AutoMode mode, int count = 3000)
	{
		var gen = GenAuto.Of<AnnotatedContact>(mode);
		return [.. Enumerable.Range(0, count).Select(i => gen.Generate(new PCG(5, (ulong)i + 1), null, out _))];
	}

	[Test]
	public void Plausible_data_satisfies_every_annotation()
	{
		foreach (var contact in Draw(AutoMode.Plausible))
		{
			AnnotatedContact.Constraints.Validate(contact).Should().BeEmpty(System.Text.Json.JsonSerializer.Serialize(contact));
		}
	}

	[Test]
	public void Plausible_data_has_real_emails_and_urls_not_just_empty_values()
	{
		var values = Draw(AutoMode.Plausible);

		values.Select(c => c.Email).Should().Contain(e => e != null && e.Contains('@'));
		values.Select(c => c.Site).Should().Contain(u => u != null && u.StartsWith("http", StringComparison.Ordinal));
		values.Select(c => c.Shade).Should().Contain(["red", "green"]);
		values.Select(c => c.Colour).Distinct().Should().BeEquivalentTo([DataColour.Red, DataColour.Green, DataColour.Blue]);
		values.Where(c => c.Password is not null).Should().OnlyContain(c => c.PasswordAgain == c.Password);
	}

	[Test]
	public void Generated_data_breaks_every_annotation() => AnnotatedContact.Constraints.Probe().NeverViolated.Should().BeEmpty();

	[Test]
	public void Adversarial_data_sits_just_outside_each_rule()
	{
		var values = Draw(AutoMode.Adversarial);

		values.Select(c => c.Email).Should().Contain(e => e != null && !e.Contains('@'));
		values.Select(c => c.Email).Should().Contain(e => e != null && e.StartsWith('@'));
		values.Select(c => c.Site).Should().Contain("javascript:alert(1)");
		values.Select(c => c.Len).Should().Contain(l => l != null && l.Length == 1);
		values.Select(c => c.Len).Should().Contain(l => l != null && l.Length == 6);
		values.Select(c => c.Level).Should().Contain(l => l < 1 || l > 3);
		values.Select(c => c.Handle).Should().Contain(["admin", "root"]);
		values
			.Select(c => c.Picture)
			.Should()
			.Contain(p => p != null && !p.EndsWith(".png", StringComparison.Ordinal) && !p.EndsWith(".jpg", StringComparison.Ordinal));
		values.Select(c => c.ColourName).Should().Contain("NotAMember");
		values.Should().Contain(c => c.PasswordAgain != c.Password);
	}

	[Test]
	public void Each_annotation_is_violated_somewhere_in_mixed_data_and_satisfied_somewhere_else()
	{
		var values = Draw(AutoMode.Mixed);
		var violated = values.SelectMany(c => AnnotatedContact.Constraints.Validate(c)).Select(v => v.ConstraintId).Distinct().ToList();

		violated.Should().Contain([
			"email-email-address",
			"site-url",
			"tel-phone",
			"len-length",
			"shade-allowed-values",
			"level-allowed-values",
			"handle-denied-values",
			"slot-denied-values",
			"blob-base-64-string",
			"card-credit-card",
			"picture-file-extensions",
			"colour-name-enum-data-type",
			"colour-number-enum-data-type",
			"colour-enum-data-type",
			"password-again-compare"
		]);
		values.Should().Contain(c => !AnnotatedContact.Constraints.Validate(c).Any());
	}
}

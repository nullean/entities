// Nullean.Entities.CsCheck — DataAnnotations the generator respects: [Range], [StringLength], [MaxLength], [MinLength], [Length], [Required], [RegularExpression],
// [EmailAddress], [Url], [Phone], [Base64String], [CreditCard], [FileExtensions], [AllowedValues], [DeniedValues] and [EnumDataType]. [Compare] is about two
// members, so it is kept by the object's plan (ObjectPlan.DrawArgs), not here.
//
// Plausible data satisfies them (a value the attributes forbid is coerced into range). Mixed and Adversarial draw the boundary of each rule as an
// edge: the smallest and largest valid value, and the value just outside, which is where an off-by-one in the rule (or in the code beside it) lives:
// no @, a leading @, a javascript: URL, a one-character [Length] value. The checks are the ones the generated rules call (AnnotationChecks), so the
// data and the rules cannot disagree about what a valid email is. A value on either side of a rule is only kept if the rule agrees it is on that side.

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using CsCheck;

namespace Nullean.Entities.CsCheck;

internal sealed record AnnotationRule(Func<object, bool> Valid, Func<object, object> Coerce, object?[] Inside, object?[] Outside);

internal static class AutoAnnotations
{
	private static readonly string[] RegexPool =
	[
		"abc",
		"a1b2",
		"ABC-123",
		"123",
		"a-b_c",
		"user@example.com",
		"https://example.com",
		"2026-01-01",
		"10.0.0.1",
		"550e8400-e29b-41d4-a716-446655440000",
	];

	public static List<AnnotationRule> RulesFor(Type memberType, IEnumerable<Attribute> attributes)
	{
		var type = Nullable.GetUnderlyingType(memberType) ?? memberType;
		var rules = new List<AnnotationRule>();
		foreach (var attribute in attributes)
		{
			var rule = attribute switch
			{
				RangeAttribute range when IsNumeric(type) => Range(type, range),
				StringLengthAttribute length when type == typeof(string) => Length(length.MinimumLength, length.MaximumLength),
				MaxLengthAttribute max when type == typeof(string) && max.Length > 0 => Length(0, max.Length),
				MinLengthAttribute min when type == typeof(string) => Length(min.Length, int.MaxValue),
				RequiredAttribute when type == typeof(string) => Required(),
				RegularExpressionAttribute regex when type == typeof(string) => Pattern(regex.Pattern),
				LengthAttribute length when type == typeof(string) => Length(length.MinimumLength, length.MaximumLength),
				EmailAddressAttribute when type == typeof(string) =>
					Checked(
						v => AnnotationChecks.IsEmail((string)v),
						_ => "user@example.com",
						["a@b.c", "user@example.com", "first.last+tag@sub.example.org"],
						["", "no-at-sign", "@leading.example", "trailing@", "a@@b.c", "plain text with spaces"]
					),
				UrlAttribute when type == typeof(string) =>
					Checked(
						v => AnnotationChecks.IsUrl((string)v),
						_ => "https://example.com",
						["http://a.b", "https://example.com/path?q=1", "ftp://files.example.com"],
						["", "example.com", "javascript:alert(1)", "mailto:a@b.c", "http:/missing-slash", "//example.com"]
					),
				PhoneAttribute when type == typeof(string) =>
					Checked(
						v => AnnotationChecks.IsPhone((string)v),
						_ => "555-0100",
						["555-0100", "+1 (555) 010-0100", "020 7946 0958 ext. 12"],
						["", "abc", "()", "555-01a0", "ext. 12"]
					),
				Base64StringAttribute when type == typeof(string) =>
					Checked(
						v => AnnotationChecks.IsBase64((string)v),
						_ => "aGVsbG8=",
						["", "YQ==", "aGVsbG8="],
						["!!not base64!!", "Y", "aGVsbG8", "====", "a b!"]
					),
				CreditCardAttribute when type == typeof(string) =>
					Checked(
						v => AnnotationChecks.IsCreditCard((string)v),
						_ => "4111111111111111",
						["4111111111111111", "4111 1111 1111 1111", "4111-1111-1111-1111"],
						["4111111111111112", "abcd", "4111-1111-1111-111a", "1"]
					),
				FileExtensionsAttribute files when type == typeof(string) => FileExtensions(files.Extensions),
				AllowedValuesAttribute allowed => Allowed(type, allowed.Values),
				DeniedValuesAttribute denied => Denied(type, denied.Values),
				EnumDataTypeAttribute enumData when enumData.EnumType.IsEnum => EnumValues(type, enumData.EnumType),
				_ => null,
			};
			if (rule is not null)
			{
				rules.Add(rule);
			}
		}
		return rules;
	}

	private static bool IsNumeric(Type t) =>
		t == typeof(int) || t == typeof(long) || t == typeof(short) || t == typeof(byte) || t == typeof(sbyte) || t == typeof(uint) || t ==
			typeof(ulong) || t == typeof(ushort) || t == typeof(double) || t == typeof(float) || t == typeof(decimal);

	private static AnnotationRule? Range(Type type, RangeAttribute range)
	{
		try
		{
			var min = (IComparable)Convert.ChangeType(range.Minimum, type, CultureInfo.InvariantCulture);
			var max = (IComparable)Convert.ChangeType(range.Maximum, type, CultureInfo.InvariantCulture);
			var outside = new List<object?>();
			if (Step(min, type, -1) is { } below)
			{
				outside.Add(below);
			}
			if (Step(max, type, +1) is { } above)
			{
				outside.Add(above);
			}
			return new AnnotationRule(
				v => ((IComparable)v).CompareTo(min) >= 0 && ((IComparable)v).CompareTo(max) <= 0,
				v => ((IComparable)v).CompareTo(min) < 0 ? min : ((IComparable)v).CompareTo(max) > 0 ? max : v,
				[min, max],
				[.. outside]
			);
		}
		catch (Exception e) when (e is FormatException or InvalidCastException or OverflowException)
		{
			return null;
		}
	}

	// One representable step away from a bound, or null where there is none (int.MaxValue + 1).
	private static object? Step(IComparable bound, Type type, int direction)
	{
		try
		{
			return bound switch
			{
				double d => direction < 0 ? Math.BitDecrement(d) : Math.BitIncrement(d),
				float f => direction < 0 ? MathF.BitDecrement(f) : MathF.BitIncrement(f),
				_ => Convert.ChangeType(Convert.ToDecimal(bound, CultureInfo.InvariantCulture) + direction, type, CultureInfo.InvariantCulture),
			};
		}
		catch (OverflowException)
		{
			return null;
		}
	}

	private static AnnotationRule Length(int min, int max) =>
		new(
			v => ((string)v).Length >= min && ((string)v).Length <= max,
			v =>
			{
				var s = (string)v;
				if (s.Length > max)
				{
					s = s[..max];
				}
				return s.Length < min ? s + new string('a', min - s.Length) : s;
			},
			[.. new[] { min, max }.Where(n => n is >= 0 and <= 10_000).Distinct().Select(n => (object?)new string('a', n))],
			[.. new[] { min - 1, max + 1 }.Where(n => n is >= 0 and <= 10_001).Select(n => (object?)new string('a', n))]
		);

	// A rule whose two sides are drawn from lists written by hand: a value is kept on a side only when the check agrees it belongs there.
	private static AnnotationRule Checked(Func<object, bool> valid, Func<object, object> coerce, IEnumerable<object?> inside, IEnumerable<object?> outside) =>
		new(valid, coerce, [.. inside.Where(v => v is not null && valid(v))], [.. outside.Where(v => v is not null && !valid(v))]);

	private static AnnotationRule FileExtensions(string configured)
	{
		var extensions = configured.Replace(" ", "").Replace(".", "").ToLowerInvariant().Split(',').Select(e => "." + e).ToArray();
		return Checked(
			v => AnnotationChecks.HasExtension((string)v, extensions),
			_ => "file" + extensions[0],
			extensions.Take(3).Select(e => (object?)("name" + e)).Append(extensions[0].ToUpperInvariant() is var upper ? "NAME" + upper : null),
			["", "noextension", "file.zzz", "file.", .. extensions.Select(e => (object?)("file" + e + "x"))]
		);
	}

	// Values of the member's own type: object.Equals, which the rule uses, tells an int from a long.
	private static IEnumerable<object?> OfType(Type type, IEnumerable<object?> values) =>
		values.Where(v => v is null ? !type.IsValueType || Nullable.GetUnderlyingType(type) is not null : v.GetType() == type);

	private static List<object?> Candidates(Type type)
	{
		if (type == typeof(string))
		{
			return ["not-listed", "", " ", "x"];
		}
		if (type == typeof(bool))
		{
			return [true, false];
		}
		if (type.IsEnum)
		{
			return [.. Enum.GetValues(type).Cast<object?>()];
		}
		var numbers = new List<object?>();
		foreach (var n in new[] { 0, 1, -1, 2, 3, 7, 42, 99, 1000 })
		{
			try
			{
				numbers.Add(Convert.ChangeType(n, type, CultureInfo.InvariantCulture));
			}
			catch (Exception e) when (e is InvalidCastException or OverflowException or FormatException)
			{
				// not a number of this type
			}
		}
		return numbers;
	}

	private static AnnotationRule Allowed(Type type, object?[] values)
	{
		var own = OfType(type, values).ToArray();
		return Checked(
			v => AnnotationChecks.IsAllowed(v, values),
			v => own.Length > 0 ? own[(uint)v.GetHashCode() % (uint)own.Length] ?? v : v,
			own,
			Candidates(type)
		);
	}

	private static AnnotationRule Denied(Type type, object?[] values)
	{
		var fine = Candidates(type).Where(c => c is not null && !AnnotationChecks.IsAllowed(c, values)).ToArray();
		return Checked(
			v => !AnnotationChecks.IsAllowed(v, values),
			v => fine.Length > 0 ? fine[(uint)v.GetHashCode() % (uint)fine.Length] ?? v : v,
			fine,
			OfType(type, values)
		);
	}

	// A string that names a member, a number the enum defines, or a value of the enum: one step outside is a name or number it does not have.
	private static AnnotationRule? EnumValues(Type type, Type enumType)
	{
		var defined = Enum.GetValues(enumType).Cast<object>().ToArray();
		if (defined.Length == 0)
		{
			return null;
		}
		var numbers = defined.Select(d => Convert.ToInt64(d, CultureInfo.InvariantCulture)).ToArray();
		var missing = Enumerable.Range(0, 1000).Select(i => (long)i).FirstOrDefault(n => !numbers.Contains(n), long.MinValue);
		if (type == typeof(string))
		{
			return Checked(
				v => ((string)v).Length == 0 || (Enum.TryParse(enumType, (string)v, out var parsed) && Enum.IsDefined(enumType, parsed)),
				_ => defined[0].ToString()!,
				defined.Select(d => (object?)d.ToString()),
				["NotAMember", " ", missing.ToString(CultureInfo.InvariantCulture), "red-ish"]
			);
		}
		if (type == enumType)
		{
			return Checked(v => Enum.IsDefined(enumType, v), _ => defined[0], defined, missing == long.MinValue ? [] : [Undefined(enumType, missing)]);
		}
		if (!IsNumeric(type) || type == typeof(double) || type == typeof(float) || type == typeof(decimal))
		{
			return null;
		}
		return Checked(
			v => Enum.IsDefined(enumType, Enum.ToObject(enumType, Convert.ToInt64(v, CultureInfo.InvariantCulture))),
			_ => Convert.ChangeType(numbers[0], type, CultureInfo.InvariantCulture),
			numbers.Select(n => Narrow(n, type)),
			missing == long.MinValue ? [] : [Narrow(missing, type)]
		);
	}

	private static object? Undefined(Type enumType, long value)
	{
		try
		{
			return Enum.ToObject(enumType, value);
		}
		catch (Exception e) when (e is OverflowException or ArgumentException)
		{
			return null;
		}
	}

	private static object? Narrow(long value, Type type)
	{
		try
		{
			return Convert.ChangeType(value, type, CultureInfo.InvariantCulture);
		}
		catch (OverflowException)
		{
			return null;
		}
	}

	private static AnnotationRule Required() => new(v => !string.IsNullOrWhiteSpace((string)v), _ => "value", ["a"], ["", " ", "\t"]);

	private static AnnotationRule? Pattern(string pattern)
	{
		try
		{
			var regex = new Regex(pattern, RegexOptions.None, TimeSpan.FromMilliseconds(200));
			var matching = RegexPool.Where(candidate => SafeMatch(regex, candidate)).ToArray();
			var failing = RegexPool.Where(candidate => !SafeMatch(regex, candidate)).Take(3).ToArray();
			return new AnnotationRule(
				v => SafeMatch(regex, (string)v),
				v => matching.Length > 0 ? matching[Math.Abs(v.GetHashCode()) % matching.Length] : v,
				[.. matching.Take(3).Cast<object?>()],
				[.. failing.Cast<object?>()]
			);
		}
		catch (ArgumentException)
		{
			return null;
		}
	}

	private static bool SafeMatch(Regex regex, string value)
	{
		try
		{
			return regex.IsMatch(value);
		}
		catch (RegexMatchTimeoutException)
		{
			return false;
		}
	}
}

/// <summary>Draws from the inner generator, then keeps the value inside the annotations, or, at the rate the mode allows, lets a violation through or draws a boundary.</summary>
internal sealed class AnnotatedGen(Gen<object?> inner, List<AnnotationRule> rules, AutoOptions options) : Gen<object?>
{
	private readonly object?[] _boundaries = [.. rules.SelectMany(r => r.Inside.Concat(r.Outside))];

	public override object? Generate(PCG pcg, Size? min, out Size size)
	{
		var edge = options.Mode switch
		{
			AutoMode.Plausible => false,
			AutoMode.Adversarial => pcg.Next(100) < 60,
			_ => pcg.Next(100) < (uint)options.EdgePercent,
		};
		if (edge && _boundaries.Length > 0)
		{
			var index = pcg.Next((uint)_boundaries.Length);
			size = new Size(index);
			return _boundaries[index];
		}
		var value = inner.Generate(pcg, min, out size);
		if (value is null || rules.All(r => r.Valid(value)))
		{
			return value;
		}
		if (options.Mode != AutoMode.Plausible && pcg.Next(100) < (uint)options.EdgePercent)
		{
			return value;
		}
		foreach (var rule in rules)
		{
			value = rule.Coerce(value);
		}
		return value;
	}
}

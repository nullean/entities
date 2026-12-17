// What the generated rules for DataAnnotations attributes call when the check is more than a comparison. Each method is the meaning of the BCL attribute of
// the same name (a test holds it to the attribute over a corpus), written without reflection so a generated set stays trim and AOT safe.

using System.Buffers.Text;
using System.ComponentModel;

namespace Nullean.Entities;

/// <summary>
/// The checks behind the rules the generator writes for <c>[EmailAddress]</c>, <c>[Url]</c>, <c>[Phone]</c>, <c>[Base64String]</c>, <c>[CreditCard]</c>, <c>[FileExtensions]</c>,
/// <c>[AllowedValues]</c>, <c>[DeniedValues]</c> and <c>[EnumDataType]</c>. Public because generated code calls them; call the attributes themselves, not these, from your own code.
/// Every check passes <c>null</c>, as DataAnnotations does: null is <c>[Required]</c>'s business.
/// </summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public static class AnnotationChecks
{
	/// <summary><c>[EmailAddress]</c>: one <c>@</c>, which is neither the first nor the last character. The BCL's own check says no more than that.</summary>
	public static bool IsEmail(string? value)
	{
		if (value is null)
		{
			return true;
		}
		var at = value.IndexOf('@', StringComparison.Ordinal);
		return at > 0 && at != value.Length - 1 && at == value.LastIndexOf('@');
	}

	/// <summary><c>[Url]</c>: starts with <c>http://</c>, <c>https://</c> or <c>ftp://</c>, in any case. A <c>javascript:</c> or <c>mailto:</c> value is not one.</summary>
	public static bool IsUrl(string? value) =>
		value is null || value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || value.StartsWith(
			"https://",
			StringComparison.OrdinalIgnoreCase
		) || value.StartsWith("ftp://", StringComparison.OrdinalIgnoreCase);

	/// <summary><c>[Phone]</c>: digits with spaces and <c>-.()</c> between them, an optional leading <c>+</c> and an optional extension (<c>ext.</c>, <c>ext</c> or <c>x</c>), with at least one digit.</summary>
	public static bool IsPhone(string? value)
	{
		if (value is null)
		{
			return true;
		}
		value = RemoveExtension(value.Replace("+", string.Empty, StringComparison.Ordinal).TrimEnd());
		var digit = false;
		foreach (var c in value)
		{
			if (char.IsDigit(c))
			{
				digit = true;
			}
			else if (!(char.IsWhiteSpace(c) || "-.()".Contains(c, StringComparison.Ordinal)))
			{
				return false;
			}
		}
		return digit;
	}

	private static string RemoveExtension(string number)
	{
		foreach (var marker in new[] { "ext.", "ext", "x" })
		{
			var at = number.LastIndexOf(marker, StringComparison.OrdinalIgnoreCase);
			if (at >= 0 && IsExtension(number[(at + marker.Length)..]))
			{
				return number[..at];
			}
		}
		return number;
	}

	private static bool IsExtension(string text)
	{
		text = text.Trim();
		if (text.Length == 0)
		{
			return false;
		}
		foreach (var c in text)
		{
			if (!char.IsDigit(c))
			{
				return false;
			}
		}
		return true;
	}

	/// <summary><c>[Base64String]</c>: a valid Base64 encoding (padding included).</summary>
	public static bool IsBase64(string? value) => value is null || Base64.IsValid(value);

	/// <summary><c>[CreditCard]</c>: digits, with spaces and dashes ignored, that pass the Luhn check.</summary>
	public static bool IsCreditCard(string? value)
	{
		if (value is null)
		{
			return true;
		}
		var sum = 0;
		var doubled = false;
		for (var i = value.Length - 1; i >= 0; i--)
		{
			var c = value[i];
			if (c is '-' or ' ')
			{
				continue;
			}
			if (c is < '0' or > '9')
			{
				return false;
			}
			var digit = (c - '0') * (doubled ? 2 : 1);
			doubled = !doubled;
			sum += (digit / 10) + (digit % 10);
		}
		return sum % 10 == 0;
	}

	/// <summary>
	/// <c>[FileExtensions]</c>: the extension of the file name is one of <paramref name="extensions"/>, each written with its dot and in lower case (<c>.png</c>).
	/// The comparison ignores case.
	/// </summary>
	public static bool HasExtension(string? value, string[] extensions)
	{
		if (value is null)
		{
			return true;
		}
		var extension = Path.GetExtension(value).ToLowerInvariant();
		return Array.IndexOf(extensions, extension) >= 0;
	}

	/// <summary>
	/// <c>[AllowedValues]</c>: <paramref name="value"/> equals one of <paramref name="allowed"/> as <c>object.Equals</c> sees it, so an <c>int</c> is never one of the <c>long</c>s
	/// and a null passes only when null is listed.
	/// </summary>
	public static bool IsAllowed(object? value, object?[] allowed)
	{
		foreach (var candidate in allowed)
		{
			if (Equals(value, candidate))
			{
				return true;
			}
		}
		return false;
	}

	/// <summary><c>[EnumDataType]</c> on a string: empty, or the name of a member of <typeparamref name="TEnum"/> (or a number it defines).</summary>
	public static bool IsEnumValue<TEnum>(string? value) where TEnum : struct, Enum =>
		string.IsNullOrEmpty(value) || (Enum.TryParse<TEnum>(value, out var parsed) && Enum.IsDefined(parsed));

	/// <summary><c>[EnumDataType]</c> on a number: the number is a defined value of <typeparamref name="TEnum"/>.</summary>
	public static bool IsEnumValue<TEnum>(long value) where TEnum : struct, Enum =>
		Enum.TryParse<TEnum>(value.ToString(System.Globalization.CultureInfo.InvariantCulture), out var parsed) && Enum.IsDefined(parsed);
}

// Also compiled into Nullean.Entities.SourceGenerators (a linked file), so the message the generator writes out at build time and the one a resource-backed
// attribute builds at run time are formatted by one function.

// netstandard2.0 in the generator has no ranges, so the plain forms stay.
#pragma warning disable IDE0057

using System.Globalization;

namespace Nullean.Entities;

/// <summary>
/// Fills the placeholders of a DataAnnotations <c>ErrorMessage</c>: <c>{0}</c> is the display name and <c>{1}</c>, <c>{2}</c> are what the attribute says (<c>[Range]</c>: the
/// minimum and the maximum). Used by generated code; it is public only because generated code calls it.
/// </summary>
public static class AnnotationMessage
{
	/// <summary>
	/// <paramref name="template"/> with <c>{n}</c> and <c>{n:format}</c> replaced by <paramref name="args"/>, and <c>{{</c> and <c>}}</c> for a brace. Unlike <c>string.Format</c> it never throws:
	/// a placeholder with no argument (<c>{3}</c>) or a malformed one stays as written.
	/// </summary>
	public static string Format(string template, params object?[] args) => Format(provider: null, template, args);

	/// <summary>The same with the culture that formats the arguments chosen (the current culture when <paramref name="provider"/> is null).</summary>
	public static string Format(IFormatProvider? provider, string template, params object?[] args)
	{
		if (template.IndexOf('{') < 0 && template.IndexOf('}') < 0)
		{
			return template;
		}
		var sb = new System.Text.StringBuilder(template.Length + 16);
		for (var i = 0; i < template.Length; i++)
		{
			var c = template[i];
			if ((c == '{' || c == '}') && i + 1 < template.Length && template[i + 1] == c)
			{
				_ = sb.Append(c);
				i++;
				continue;
			}
			if (c != '{')
			{
				_ = sb.Append(c);
				continue;
			}
			var close = template.IndexOf('}', i + 1);
			if (close < 0)
			{
				_ = sb.Append(c);
				continue;
			}
			var inside = template.Substring(i + 1, close - i - 1);
			var colon = inside.IndexOf(':');
			var indexText = colon < 0 ? inside : inside.Substring(0, colon);
			var spec = colon < 0 ? null : inside.Substring(colon + 1);
			if (!int.TryParse(indexText, NumberStyles.None, CultureInfo.InvariantCulture, out var index) || index >= args.Length)
			{
				_ = sb.Append(c);
				continue;
			}
			var arg = args[index];
			_ = sb.Append(arg is IFormattable formattable && spec is not null ? formattable.ToString(spec, provider) : Convert.ToString(arg, provider));
			i = close;
		}
		return sb.ToString();
	}
}

// Also compiled into Nullean.Entities.SourceGenerators (a linked file), so the generator and the library cannot disagree about an id.

// netstandard2.0 in the generator has no ^1 index or ranges, so the plain forms stay.
#pragma warning disable IDE0056, IDE0057

namespace Nullean.Entities;

/// <summary>The id a constraint gets from the member that declares it.</summary>
public static class ConstraintName
{
	/// <summary>
	/// The constraint id for a member name: <c>PathPrefixesUnique</c> becomes <c>path-prefixes-unique</c>, <c>URLPath</c> becomes <c>url-path</c>, <c>EntryTitleMax80</c> becomes <c>entry-title-max-80</c>.
	/// The source generator names every constraint this way, so <c>ConstraintName.Of(nameof(Rules.PathPrefixesUnique))</c> is the id a violation of that rule carries.
	/// </summary>
	public static string Of(string memberName)
	{
		var sb = new System.Text.StringBuilder(memberName.Length + 8);
		for (var i = 0; i < memberName.Length; i++)
		{
			var c = memberName[i];
			if (c == '_')
			{
				if (sb.Length > 0 && sb[sb.Length - 1] != '-')
				{
					_ = sb.Append('-');
				}
				continue;
			}
			if (char.IsUpper(c) && sb.Length > 0 && sb[sb.Length - 1] != '-')
			{
				var previous = memberName[i - 1];
				var nextIsLower = i + 1 < memberName.Length && char.IsLower(memberName[i + 1]);
				if (char.IsLower(previous) || char.IsDigit(previous) || (char.IsUpper(previous) && nextIsLower))
				{
					_ = sb.Append('-');
				}
			}
			if (char.IsDigit(c) && sb.Length > 0 && char.IsLetter(sb[sb.Length - 1]))
			{
				_ = sb.Append('-');
			}
			_ = sb.Append(char.ToLowerInvariant(c));
		}
		return sb.ToString();
	}

	/// <summary>The id of a rule that has only its message to go by: <c>"Every title is valid."</c> becomes <c>every-title-is-valid</c>. Null when the message has no letter or digit.</summary>
	public static string? FromMessage(string message)
	{
		var sb = new System.Text.StringBuilder(message.Length);
		var separate = false;
		foreach (var c in message)
		{
			// An apostrophe is part of its word: "an order's total" is "an-orders-total".
			if (c is '\'' or '\u2019')
			{
				continue;
			}
			if (!char.IsLetterOrDigit(c))
			{
				separate = sb.Length > 0;
				continue;
			}
			if (separate)
			{
				_ = sb.Append('-');
				separate = false;
			}
			_ = sb.Append(char.ToLowerInvariant(c));
		}
		return sb.Length == 0 ? null : sb.ToString();
	}

	/// <summary>
	/// What a lambda is about, as part of an id: <c>b =&gt; b.Version</c> is <c>version</c>, <c>b =&gt; b.Address.City</c> is <c>address-city</c>,
	/// <c>b =&gt; b.ClearDone()</c> is <c>clear-done</c>. Null for anything else (arithmetic, <c>with</c>, a chain of calls, a method group): no name can be read from it.
	/// </summary>
	public static string? FromLambda(string? lambda)
	{
		if (Path(lambda) is not { Length: > 0 } path)
		{
			return null;
		}
		var sb = new System.Text.StringBuilder();
		foreach (var segment in path.Split('.'))
		{
			_ = sb.Append(sb.Length == 0 ? "" : "-").Append(Of(segment));
		}
		return sb.ToString();
	}

	/// <summary>The id of a <c>Unique</c> rule: <c>items-unique-id</c>, or <c>tags-unique</c> when the key is the item itself.</summary>
	public static string? Unique(string? items, string? key) =>
		FromLambda(items) is not { } of
			? null
			: Path(key) switch
			{
				null => null,
				{ Length: 0 } => $"{of}-unique",
				_ => $"{of}-unique-{FromLambda(key)}",
			};

	/// <summary>The id of an <c>Each</c> rule whose message is built from the item: <c>pages-each</c>.</summary>
	public static string? Each(string? items) => FromLambda(items) is { } of ? $"{of}-each" : null;

	/// <summary>The id of an <c>EachCheck</c> rule: <c>pages-each-check</c>.</summary>
	public static string? EachCheck(string? items) => FromLambda(items) is { } of ? $"{of}-each-check" : null;

	/// <summary>The id of a <c>MonotonicPerKey</c> rule: <c>entries-updated-never-decreases</c>, from the items and the value of each item.</summary>
	public static string? MonotonicPerKey(string? items, string? value, bool nonDecreasing) =>
		FromLambda(items) is { } of && FromLambda(value) is { } by ? $"{of}-{by}-never-{(nonDecreasing ? "decreases" : "increases")}" : null;

	/// <summary>The id of a <c>Monotonic</c> rule.</summary>
	public static string? Monotonic(string? selector, bool nonDecreasing) =>
		FromLambda(selector) is { } of ? $"{of}-never-{(nonDecreasing ? "decreases" : "increases")}" : null;

	/// <summary>The id of an <c>Idempotent</c> rule.</summary>
	public static string? Idempotent(string? action) => FromLambda(action) is { } of ? $"{of}-idempotent" : null;

	/// <summary>The id of a <c>Conserves</c> rule.</summary>
	public static string? Conserves(string? selector) => FromLambda(selector) is { } of ? $"{of}-conserved" : null;

	/// <summary>The id of an <c>OrderIndependent</c> rule.</summary>
	public static string? OrderIndependent(string? items, string? result) =>
		FromLambda(items) is { } of && FromLambda(result) is { } by ? $"{by}-ignores-order-of-{of}" : null;

	/// <summary>The id of a <c>Transitions</c> rule.</summary>
	public static string? Transitions(string? selector) => FromLambda(selector) is { } of ? $"{of}-transitions" : null;

	// "x => x.A.B(...)" is "A.B", "x => x" is "", anything that is not a member path on the lambda's own parameter is null.
	private static string? Path(string? lambda)
	{
		if (lambda is null)
		{
			return null;
		}
		var arrow = lambda.IndexOf("=>", System.StringComparison.Ordinal);
		if (arrow < 0)
		{
			return null;
		}
		var parameter = lambda.Substring(0, arrow).Trim().Trim('(', ')').Trim();
		if (parameter.StartsWith("static ", System.StringComparison.Ordinal))
		{
			parameter = parameter.Substring("static ".Length).Trim().Trim('(', ')').Trim();
		}
		// "(Board b)" names its parameter last
		parameter = parameter.Substring(parameter.LastIndexOf(' ') + 1);
		var body = lambda.Substring(arrow + 2).Trim();
		if (body == parameter)
		{
			return "";
		}
		if (parameter.Length == 0 || !body.StartsWith(parameter + ".", System.StringComparison.Ordinal))
		{
			return null;
		}
		var path = body.Substring(parameter.Length + 1);
		var end = 0;
		while (end < path.Length && (char.IsLetterOrDigit(path[end]) || path[end] is '_' or '.'))
		{
			end++;
		}
		if (end < path.Length && !IsOneCall(path, end))
		{
			return null;
		}
		path = path.Substring(0, end);
		return path.Length == 0 || path[0] == '.' || path[path.Length - 1] == '.' ? null : path;
	}

	// Whether what starts at open is one argument list that runs to the end: "ClearDone()", not "Sort().Trim()" or "Count + Max(1)".
	private static bool IsOneCall(string path, int open)
	{
		if (path[open] != '(' || path[path.Length - 1] != ')')
		{
			return false;
		}
		var depth = 0;
		for (var i = open; i < path.Length; i++)
		{
			depth += path[i] == '(' ? 1 : path[i] == ')' ? -1 : 0;
			if (depth == 0)
			{
				return i == path.Length - 1;
			}
		}
		return false;
	}
}

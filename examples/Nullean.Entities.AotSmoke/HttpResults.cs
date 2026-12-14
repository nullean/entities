using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Nullean.Entities.AspNetCore;

namespace Nullean.Entities.AotSmoke;

public sealed record Visitor(int Age)
{
	public static readonly ConstraintSet<Visitor> Rules = Constraints<Visitor>
		.Define
		.Must(v => v.Age >= 0, "an age is never negative")
		.Must(v => v.Age < 100, "that is very old")
		.Configure(rule => rule.Named("age").WithSeverity(Severity.Warning));
}

// only the app's own type: what ToHttpResult writes around it is the library's to serialise
[JsonSourceGenerationOptions(System.Text.Json.JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(Visitor))]
internal sealed partial class VisitorJson : JsonSerializerContext;

internal static class HttpResults
{
	/// <summary>Runs a result the way an endpoint would, and returns what it wrote.</summary>
	public static async Task<(int Status, string Body)> Execute(IResult result)
	{
		var services = new ServiceCollection();
		_ = services.AddLogging().AddProblemDetails().ConfigureHttpJsonOptions(o => o.SerializerOptions.TypeInfoResolverChain.Insert(0, VisitorJson.Default));
		await using var provider = services.BuildServiceProvider();
		var context = new DefaultHttpContext { RequestServices = provider };
		using var body = new MemoryStream();
		context.Response.Body = body;
		await result.ExecuteAsync(context);
		return (context.Response.StatusCode, System.Text.Encoding.UTF8.GetString(body.ToArray()));
	}

	public static async Task<bool> Answers(Func<IResult> result, int status, string contains)
	{
		try
		{
			var (actual, body) = await Execute(result());
			return actual == status && body.Contains(contains, StringComparison.Ordinal);
		}
		catch (Exception e)
		{
			Console.WriteLine(e.Message);
			return false;
		}
	}

	public static IResult Apply(int from, int to) => Visitor.Rules.ApplyDetailed(new Visitor(from), v => v with { Age = to }).ToHttpResult();
}

using System.Buffers;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using JsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace Nullean.Entities.AspNetCore;

// lower-case names, so the app's naming policy sees what it would see on the wire
internal sealed record Notice(string? member, string? constraintId, string severity, string message);

internal sealed record Noticed(object? value, Notice[] notices);

[JsonSerializable(typeof(Notice[]))]
internal sealed partial class NoticeJson : JsonSerializerContext;

// 200 with { "value": ..., "notices": [...] }. Written by hand: under NativeAOT an app can register T with its JSON context,
// but not a wrapper around T that it cannot name. The value is serialised exactly as TypedResults.Ok(value) would.
internal sealed class NoticedResult<T>(T value, IReadOnlyList<Violation> violations) : IResult, IStatusCodeHttpResult, IValueHttpResult
{
	// the notices' metadata under the app's own options (naming, ignored nulls, encoder), built once per options instance
	private static readonly ConditionalWeakTable<JsonSerializerOptions, JsonTypeInfo<Notice[]>> Metadata = [];

	private readonly Notice[] _notices = [.. violations.Select(v => new Notice(v.Member, v.ConstraintId, v.Severity.ToString(), v.Message))];

	public int? StatusCode => StatusCodes.Status200OK;

	public object? Value => new Noticed(value, _notices);

	public async Task ExecuteAsync(HttpContext httpContext)
	{
		var options = (httpContext.RequestServices.GetService<IOptions<JsonOptions>>()?.Value ?? new JsonOptions()).SerializerOptions;
		var valueInfo = InfoFor<T>(options);
		var noticesInfo = Metadata.GetValue(options, static o => InfoFor<Notice[]>(new JsonSerializerOptions(o) { TypeInfoResolver = NoticeJson.Default }));

		var buffer = new ArrayBufferWriter<byte>();
		var writing = new JsonWriterOptions { Encoder = options.Encoder, Indented = options.WriteIndented };
		using (var writer = new Utf8JsonWriter(buffer, writing))
		{
			writer.WriteStartObject();
			writer.WritePropertyName(Name("value"));
			JsonSerializer.Serialize(writer, value, valueInfo);
			writer.WritePropertyName(Name("notices"));
			JsonSerializer.Serialize(writer, _notices, noticesInfo);
			writer.WriteEndObject();
		}

		httpContext.Response.StatusCode = StatusCodes.Status200OK;
		httpContext.Response.ContentType = "application/json; charset=utf-8";
		_ = await httpContext.Response.BodyWriter.WriteAsync(buffer.WrittenMemory, httpContext.RequestAborted).ConfigureAwait(false);

		string Name(string name) => options.PropertyNamingPolicy?.ConvertName(name) ?? name;
	}

	private static JsonTypeInfo<TInfo> InfoFor<TInfo>(JsonSerializerOptions options) =>
#if NET11_0_OR_GREATER
		options.GetTypeInfo<TInfo>();
#else
		(JsonTypeInfo<TInfo>)options.GetTypeInfo(typeof(TInfo));
#endif
}

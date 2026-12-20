using System.Diagnostics;

namespace Payments.Api.Errors;

public static class Problems
{
    /// <summary>RFC 7807 response with `code` and `traceId` extensions (plus any extra properties).</summary>
    public static IResult Create(HttpContext ctx, int status, string code, string title, object? extensions = null)
    {
        var ext = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["traceId"] = Activity.Current?.TraceId.ToString() ?? ctx.TraceIdentifier,
        };
        if (extensions != null)
            foreach (var p in extensions.GetType().GetProperties())
                ext[char.ToLowerInvariant(p.Name[0]) + p.Name[1..]] = p.GetValue(extensions);
        return Results.Problem(title: title, statusCode: status, extensions: ext);
    }
}

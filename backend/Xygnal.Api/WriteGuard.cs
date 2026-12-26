using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Xygnal.Application.Growth;

namespace Xygnal.Api;

/// <summary>Both transports commit a fingerprint with the change. No cached responses
/// that could expose removed evidence or an earlier, more privileged view.</summary>
public sealed class WriteGuard(XygnalDbContext db, Actor actor, TimeProvider clock)
{
    public static async Task BufferRequest(HttpContext context, RequestDelegate next)
    {
        var mcp = context.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase);
        if (mcp || (context.GetRouteValue("slug") != null && !HttpMethods.IsGet(context.Request.Method) &&
            context.RequestServices.GetRequiredService<Actor>().IsDelegated))
        {
            const int limit = 256 * 1024;
            if (context.Request.ContentLength > limit) throw new RuleException(413, "Request too large.");
            // Enforce the same cap for chunked bodies before the binder buffers them.
            if (context.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } size)
                size.MaxRequestBodySize = Math.Min(size.MaxRequestBodySize ?? limit, limit);
            if (!mcp) context.Request.EnableBuffering(limit, limit);
        }
        await next(context);
    }

    public static async ValueTask<object?> Filter(EndpointFilterInvocationContext call, EndpointFilterDelegate next)
    {
        var http = call.HttpContext;
        var request = http.Request;
        var actor = http.RequestServices.GetRequiredService<Actor>();
        if (!actor.IsDelegated || HttpMethods.IsGet(request.Method)) return await next(call);
        if (!Guid.TryParse(request.Headers["Idempotency-Key"], out var key))
            throw new RuleException(400, "Supply a UUID in the Idempotency-Key header.");
        if (call.Arguments.OfType<OutcomeRequest>().Any(outcome => outcome.IdempotencyKey != key))
            throw new RuleException(400, "Use the same UUID in Idempotency-Key and the outcome's idempotencyKey.");
        request.Body.Position = 0;
        var hash = await SHA256.HashDataAsync(request.Body, http.RequestAborted);
        return await http.RequestServices.GetRequiredService<WriteGuard>().RunAsync(key,
            new { request.Method, Path = request.Path.Value, Query = request.QueryString.Value, hash },
            async () => await next(call), http.RequestAborted);
    }

    public async Task<object?> RunAsync(Guid key, object input, Func<Task<object?>> operation, CancellationToken ct)
    {
        if (key == Guid.Empty) throw new RuleException(400, "Use a non-empty UUID for this action.");
        if (!actor.IsMember) throw new RuleException(403, "Member access required.");
        var fingerprint = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(input)));
        // The same request sent again waits here until the first one has ended.
        await using var tx = await db.BeginWorkspaceWriteAsync(actor.WorkspaceId, ct);
        var prior = await db.WriteReceipts.AsNoTracking().SingleOrDefaultAsync(r =>
            r.WorkspaceId == actor.WorkspaceId && r.UserId == actor.UserId && r.Key == key, ct);
        if (prior != null && prior.Fingerprint != fingerprint)
            throw new RuleException(409, "This key was used for a different operation.");
        if (prior != null) return new { replayed = true, idempotencyKey = key };

        var result = await operation();
        if (result is IStatusCodeHttpResult { StatusCode: >= 400 }) return result;
        db.WriteReceipts.Add(new WriteReceipt
        {
            WorkspaceId = actor.WorkspaceId,
            UserId = actor.UserId,
            Key = key,
            Fingerprint = fingerprint,
            At = clock.GetUtcNow()
        });
        await db.SaveChangesAsync(ct);
        if (tx != null) await tx.CommitAsync(ct);
        return result;
    }
}

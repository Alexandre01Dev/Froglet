using System.Text.Json;
using Froglet.Registry.Store;
using Froglet.Registry.Web;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace Froglet.Registry;

public static partial class RegistryApp
{
    /// <summary>
    /// The AI skills of a version (Docs/FROGPKG.md, "AI skills"): each skill with its review, quarantine, reports and
    /// what changed since the previous version; a skill's text as plain text, never rendered; a reader's report; and
    /// the notices an account received (a skill of theirs held back or released).
    /// </summary>
    private static void MapAiSkills(WebApplication app, RegistryService registry, Limits limits)
    {
        app.MapGet("/api/v2/packages/{name}/{version}/ai", async (HttpContext context, string name, string version) =>
        {
            IReadOnlyList<AiSkillView> skills = await registry.AiSkillsAsync(name, version, context.RequestAborted);
            context.Response.Headers.AccessControlAllowOrigin = "*";
            context.Response.Headers.CacheControl = BlobKeys.CacheControl(BlobCache.Short);
            await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(new
            {
                name,
                version,
                skills = skills.Select(skill => new
                {
                    name = skill.Name,
                    origin = skill.Origin,
                    sha256 = skill.Sha256,
                    description = skill.Description,
                    appliesTo = skill.AppliesTo,
                    generator = skill.Generator,
                    review = skill.Review,
                    quarantined = skill.Quarantined,
                    quarantineReason = skill.QuarantineReason,
                    reports = skill.Reports,
                    previousVersion = skill.PreviousVersion,
                    diff = skill.Diff?.Select(line => new { kind = line.Kind, text = line.Text }),
                    text = $"/api/v2/packages/{Uri.EscapeDataString(name)}/{Uri.EscapeDataString(version)}/ai/{skill.Name}",
                }),
            }));
        });

        app.MapGet("/api/v2/packages/{name}/{version}/ai/{skill}", async (HttpContext context, string name, string version, string skill) =>
        {
            string text = await registry.SkillTextAsync(name, version, skill, context.RequestAborted);
            // Plain text, never sniffed nor rendered: a skill is read as its bytes, the way an agent reads it. The
            // headers every answer gets are set as the response starts (SecurityHeaders.Apply): asked for, not set here.
            context.Response.ContentType = "text/plain; charset=utf-8";
            SecurityHeaders.UseInertPolicy(context);
            context.Response.Headers.CacheControl = BlobKeys.CacheControl(BlobCache.Immutable);
            await context.Response.WriteAsync(text, context.RequestAborted);
        });

        app.MapPost("/api/v2/packages/{name}/{version}/ai/{skill}/report", async (HttpContext context, string name, string version, string skill) =>
        {
            string ip = Ip(context, registry);
            if (!limits.ApiWrites.TryAcquire(ip, out _))
            {
                await ApiError(context, 429, "Too many requests.");
                return;
            }
            Caller? caller = await registry.AuthenticateAsync(context.Request.Headers.Authorization, context.RequestAborted);
            if (caller is null)
            {
                await ApiError(context, 401, "Missing or invalid token: a report comes from an account.");
                return;
            }
            Dictionary<string, string?>? body;
            try
            {
                body = await JsonSerializer.DeserializeAsync<Dictionary<string, string?>>(context.Request.Body, cancellationToken: context.RequestAborted);
            }
            catch (JsonException)
            {
                await ApiError(context, 400, "Expected {\"reason\": \"…\"}.");
                return;
            }
            bool quarantined = await registry.ReportSkillAsync(caller, name, version, skill, body?.GetValueOrDefault("reason"), ip, context.RequestAborted);
            await Json(context, 201, JsonSerializer.SerializeToUtf8Bytes(new { reported = true, quarantined }));
        });

        app.MapGet("/api/v2/me/notifications", async (HttpContext context) =>
        {
            Caller? caller = await registry.AuthenticateAsync(context.Request.Headers.Authorization, context.RequestAborted);
            if (caller is null)
            {
                await ApiError(context, 401, "Missing or invalid token.");
                return;
            }
            List<Notification> notices = await registry.Repository.NotificationsAsync(caller.User.Id, 50, context.RequestAborted);
            context.Response.Headers.CacheControl = "no-store";
            await Json(context, 200, JsonSerializer.SerializeToUtf8Bytes(notices.Select(notice => new
            {
                at = DateTimeOffset.FromUnixTimeMilliseconds(notice.CreatedAt),
                kind = notice.Kind,
                target = notice.Target,
                text = notice.Text,
            })));
        });
    }
}

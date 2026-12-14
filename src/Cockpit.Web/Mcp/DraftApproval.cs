using System.Text.Json;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;

public static class DraftApproval
{
    public static void MapDraftApproval(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/commands/mcp/{area}/{id:guid}")
            .RequireAuthorization(new AuthorizeAttribute {
                AuthenticationSchemes = CookieAuthenticationDefaults.AuthenticationScheme,
                Roles = "admin,writer"
            });
        group.MapGet("", (HttpContext context, string area, Guid id, McpDrafts drafts, UserStore users, IAntiforgery csrf, Cockpit.Application.IHistoryStore history) =>
        {
            var account = users.Find(context.User.Identity!.Name!);
            if (account is null) return Results.Unauthorized();
            var preview = drafts.Review(account, area, id);
            var activeDays = history.Policy.RetentionDays;
            var warning = preview.Value is SettingsInput input && input.RetentionDays < activeDays
                ? $"<p><strong>Aufbewahrung von {activeDays} auf {input.RetentionDays} Tage verkürzen. Ältere Messwerte werden gelöscht.</strong></p>"
                : "";
            var token = csrf.GetAndStoreTokens(context);
            var details = JsonSerializer.Serialize(preview.Value, new JsonSerializerOptions { WriteIndented = true });
            string Encode(string value) => HtmlEncoder.Default.Encode(value);
            context.Response.Headers.ContentSecurityPolicy = "default-src 'none'; form-action 'self'; frame-ancestors 'none'; base-uri 'none'";
            return Results.Content($"""
                <!doctype html><html lang="de"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
                <title>MCP-Freigabe</title><main><h1>Änderung prüfen</h1>
                <p>Client {Encode(preview.Client ?? "")} · {Encode(area)} · {id}</p>
                {warning}
                <pre>{Encode(details)}</pre>
                <p>Gültig bis {preview.Expires:O}. Die Freigabe erlaubt dem Client die einmalige Ausführung.</p>
                <form method="post"><input type="hidden" name="{Encode(token.FormFieldName)}" value="{Encode(token.RequestToken!)}">
                <input type="hidden" name="challenge" value="{preview.Challenge}">
                <button>Diese Änderung freigeben</button></form></main></html>
                """, "text/html; charset=utf-8");
        });
        group.MapPost("", async (HttpContext context, string area, Guid id, McpDrafts drafts, UserStore users) =>
        {
            var account = users.Find(context.User.Identity!.Name!);
            if (account is null) return Results.Unauthorized();
            var form = await context.Request.ReadFormAsync(context.RequestAborted);
            if (!Guid.TryParse(form["challenge"], out var challenge)) return Results.BadRequest();
            drafts.Review(account, area, id, challenge);
            return Results.Text("Freigegeben. Der Client muss die Änderung vor Ablauf bestätigen.");
        }).RequireRateLimiting("commands");
    }
}

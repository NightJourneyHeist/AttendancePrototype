using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using System.Net;

namespace GrandPrix.Server.Admin;

public static class AdminDashboard
{
    public static void MapAdminEndpoints(
        this WebApplication app,
        string masterDbFile)
    {
        // Display the dashboard.
        app.MapGet("/admin", (HttpContext context) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            string htmlPath = Path.Combine(
                app.Environment.ContentRootPath,
                "Admin",
                "AdminPage.html"
            );

            if (!File.Exists(htmlPath))
                return Results.NotFound("AdminPage.html not found.");

            return Results.Content(
                File.ReadAllText(htmlPath),
                "text/html"
            );
        });

        // Generate an activation code.
        app.MapPost("/admin/activation", async (
            HttpContext context,
            ActivationCodeRequest request) =>
        {
            if (!IsLocalRequest(context))
                return Results.StatusCode(403);

            if (string.IsNullOrWhiteSpace(request.StudentEmail))
            {
                return Results.BadRequest(new
                {
                    message = "Please enter a university email."
                });
            }

            try
            {
                string? code = await DatabaseManager.IssueActivationCodeAsync(
                    masterDbFile,
                    request.StudentEmail.Trim()
                );

                if (code == null)
                {
                    return Results.BadRequest(new
                    {
                        message = "Student not found or account already activated."
                    });
                }

                return Results.Ok(new
                {
                    code,
                    message = "Activation code generated successfully.",
                    expiresInMinutes = 15
                });
            }
            catch (Exception ex)
            {
                return Results.BadRequest(new
                {
                    message = ex.Message
                });
            }
            
        });
    }

    private static bool IsLocalRequest(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;

        return address != null && IPAddress.IsLoopback(address);
    }
}

public record ActivationCodeRequest(string StudentEmail);
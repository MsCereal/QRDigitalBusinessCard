using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DBPBusinessCardEditable.Filters;

/// <summary>
/// When a form's anti-forgery check fails (expired or mismatched token), send the user to the
/// login page with a "session expired" message instead of a bare HTTP 400 page, and log the reason.
///  - [ValidateAntiForgeryToken] does not throw: it returns an "anti-forgery validation failed" result,
///    which OnResultExecutionAsync replaces.
///  - OnException covers code that validates the token itself and throws.
/// </summary>
public sealed class AntiforgeryExceptionFilter : IExceptionFilter, IAsyncAlwaysRunResultFilter
{
    private const string LoginUrl = "/login?reason=session_expired";

    public void OnException(ExceptionContext context)
    {
        if (context.Exception is not AntiforgeryValidationException)
            return;
        Log(context.HttpContext, context.Exception.Message);
        context.ExceptionHandled = true;
        context.Result = new RedirectResult(LoginUrl);
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (context.Result is IAntiforgeryValidationFailedResult)
        {
            Log(context.HttpContext, await FailureReason(context.HttpContext));
            context.Result = new RedirectResult(LoginUrl);
        }
        await next();
    }

    /// <summary>Validates again only to read the exact reason (e.g. "cookie not present", "different user").</summary>
    private static async Task<string> FailureReason(HttpContext http)
    {
        try
        {
            var af = http.RequestServices.GetRequiredService<IAntiforgery>();
            await af.ValidateRequestAsync(http);
            return "unknown";
        }
        catch (AntiforgeryValidationException ex) { return ex.Message; }
        catch (System.Exception ex)               { return ex.GetType().Name + ": " + ex.Message; }
    }

    private static void Log(HttpContext http, string reason) =>
        http.RequestServices.GetService<ILogger<AntiforgeryExceptionFilter>>()?
            .LogWarning("Anti-forgery check failed on {Path}: {Reason} Signed-in user: {User}. Sent the user to login.",
                        http.Request.Path, reason, http.User?.Identity?.IsAuthenticated == true ? http.User.Identity!.Name : "(none)");
}

using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Core.Infrastructure;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace MediCare.Web.Security;

/// <summary>
/// When a form's anti-forgery token is no longer valid (the page was open across a restart or for a long time),
/// MVC answers with a bare "HTTP ERROR 400". This sends the user back to the page they came from with a
/// short message, so they can simply submit again.
/// </summary>
public sealed class ExpiredFormFilter : IAlwaysRunResultFilter
{
    private readonly ITempDataDictionaryFactory _tempData;

    public ExpiredFormFilter(ITempDataDictionaryFactory tempData) => _tempData = tempData;

    public void OnResultExecuting(ResultExecutingContext context)
    {
        if (context.Result is not IAntiforgeryValidationFailedResult)
            return;

        var http = context.HttpContext;
        // The normal TempData save filter doesn't run when anti-forgery stops the request, so save it here.
        var tempData = _tempData.GetTempData(http);
        tempData["Error"] = "This page was open for a while, so it expired. Please try again.";
        tempData.Save();
        context.Result = new RedirectResult(BackUrl(http));
    }

    public void OnResultExecuted(ResultExecutedContext context) { }

    // The page the form was on (same site only); a GET page with the same path otherwise.
    private static string BackUrl(HttpContext http)
    {
        if (Uri.TryCreate(http.Request.Headers.Referer.ToString(), UriKind.Absolute, out var referer)
            && string.Equals(referer.Host, http.Request.Host.Host, StringComparison.OrdinalIgnoreCase))
            return referer.PathAndQuery;

        var path = http.Request.Path.Value ?? "/";
        return path.StartsWith("/Account/", StringComparison.OrdinalIgnoreCase) ? path : "/";
    }
}

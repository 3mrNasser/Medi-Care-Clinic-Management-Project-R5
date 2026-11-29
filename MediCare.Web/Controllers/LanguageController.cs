using MediCare.Web.Localization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace MediCare.Web.Controllers;

/// <summary>The header language toggle: saves English or Arabic in a cookie and goes back to the same page.</summary>
public class LanguageController : Controller
{
    // Changing the language is harmless, so a page left open for hours can still switch (no anti-forgery check).
    [HttpPost]
    [IgnoreAntiforgeryToken]
    public IActionResult Set(string? culture, string? returnUrl)
    {
        var chosen = Lang.Cultures.FirstOrDefault(c => c.Name.Equals(culture, StringComparison.OrdinalIgnoreCase))?.Name
                     ?? Lang.EnglishName;

        Response.Cookies.Append(
            CookieRequestCultureProvider.DefaultCookieName,
            CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(chosen)),
            new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, SameSite = SameSiteMode.Lax, Secure = Request.IsHttps });

        return LocalRedirect(!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }
}

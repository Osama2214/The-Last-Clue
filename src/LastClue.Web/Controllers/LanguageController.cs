using LastClue.Web.Localization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;

namespace LastClue.Web.Controllers;

/// <summary>Stores the chosen interface language in a cookie and returns to the same page.</summary>
public sealed class LanguageController : Controller
{
    [HttpGet("/language/{code}")]
    public IActionResult Set(string code, string? returnUrl)
    {
        if (!SiteLanguages.All.Contains(code, StringComparer.Ordinal))
            return NotFound();

        Response.Cookies.Append(CookieRequestCultureProvider.DefaultCookieName, SiteLanguages.CookieValue(code),
            new CookieOptions
            {
                Expires = DateTimeOffset.UtcNow.AddYears(1),
                IsEssential = true,
                HttpOnly = true,
                SameSite = SameSiteMode.Lax,
                Secure = Request.IsHttps
            });
        return LocalRedirect(Url.IsLocalUrl(returnUrl) ? returnUrl : "/");
    }
}

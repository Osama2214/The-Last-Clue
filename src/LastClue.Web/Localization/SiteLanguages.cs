using System.Globalization;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Localization;

namespace LastClue.Web.Localization;

/// <summary>The interface languages a player can pick, and helpers the layout uses.</summary>
public static class SiteLanguages
{
    public const string English = "en";
    public const string Arabic = "ar";

    public static readonly string[] All = [English, Arabic];

    public static string Current => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == Arabic ? Arabic : English;

    public static bool IsRightToLeft => Current == Arabic;

    public static string Direction => IsRightToLeft ? "rtl" : "ltr";

    public static string CookieValue(string language) =>
        CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(English, language));

    /// <summary>The translations the page scripts need. English needs none because the key is the text.</summary>
    public static IReadOnlyDictionary<string, string> ClientText(IStringLocalizer localizer) =>
        IsRightToLeft
            ? localizer.GetAllStrings(includeParentCultures: false)
                .Where(text => !text.ResourceNotFound)
                .ToDictionary(text => text.Name, text => text.Value, StringComparer.Ordinal)
            : new Dictionary<string, string>();
}

using System.Globalization;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc.ModelBinding.Metadata;
using Microsoft.Extensions.Localization;

namespace MediCare.Web.Localization;

/// <summary>The two site languages (English is the default) and the cookie that remembers the choice.</summary>
public static class Lang
{
    public const string EnglishName = "en-US";
    public const string ArabicName = "ar-EG";

    /// <summary>English, then Arabic (Egypt, Gregorian calendar). Arabic keeps Latin digits and "." decimals
    /// so number inputs, fees and form posts read the same in both languages.</summary>
    public static IList<CultureInfo> Cultures { get; } = new List<CultureInfo>
    {
        new(EnglishName),
        CreateArabic(),
    };

    /// <summary>True when the current request is in Arabic (right-to-left).</summary>
    public static bool IsArabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ar";

    /// <summary>Culture name for the toggle: the other language.</summary>
    public static string Other => IsArabic ? EnglishName : ArabicName;

    public static void Configure(RequestLocalizationOptions options)
    {
        options.DefaultRequestCulture = new RequestCulture(EnglishName);
        options.SupportedCultures = Cultures;
        options.SupportedUICultures = Cultures;
        // Only the cookie set by the header toggle: the site opens in English for everyone else.
        options.RequestCultureProviders = new List<IRequestCultureProvider> { new CookieRequestCultureProvider() };
    }

    /// <summary>Translates MVC's built-in model binding messages (e.g. "The value 'x' is invalid.").</summary>
    public static void LocalizeModelBinding(DefaultModelBindingMessageProvider p, IStringLocalizer l)
    {
        p.SetAttemptedValueIsInvalidAccessor((v, f) => l["The value '{0}' is not valid for {1}.", v, f]);
        p.SetMissingBindRequiredValueAccessor(f => l["A value for the '{0}' field was not provided.", f]);
        p.SetMissingKeyOrValueAccessor(() => l["A value is required."]);
        p.SetMissingRequestBodyRequiredValueAccessor(() => l["A value is required."]);
        p.SetNonPropertyAttemptedValueIsInvalidAccessor(v => l["The value '{0}' is not valid.", v]);
        p.SetNonPropertyUnknownValueIsInvalidAccessor(() => l["The supplied value is invalid."]);
        p.SetNonPropertyValueMustBeANumberAccessor(() => l["The field must be a number."]);
        p.SetUnknownValueIsInvalidAccessor(f => l["The supplied value is invalid for {0}.", f]);
        p.SetValueIsInvalidAccessor(v => l["The value '{0}' is invalid.", v]);
        p.SetValueMustBeANumberAccessor(f => l["The field {0} must be a number.", f]);
        p.SetValueMustNotBeNullAccessor(v => l["The value '{0}' is invalid.", v]);
    }

    private static CultureInfo CreateArabic()
    {
        var arabic = (CultureInfo)new CultureInfo(ArabicName).Clone();
        arabic.NumberFormat = (NumberFormatInfo)CultureInfo.InvariantCulture.NumberFormat.Clone();
        arabic.DateTimeFormat.Calendar = new GregorianCalendar();
        return arabic;
    }
}

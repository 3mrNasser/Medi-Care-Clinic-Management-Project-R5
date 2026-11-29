using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using MediCare.Web;
using MediCare.Web.Localization;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace MediCare.Tests.UI;

/// <summary>
/// English / Arabic: the site opens in English, the header toggle switches to Arabic (right-to-left,
/// translated text and messages) and back, and the choice is remembered in a cookie.
/// </summary>
public sealed partial class LanguageUiTests : IClassFixture<MediCareWebFactory>
{
    private readonly MediCareWebFactory _factory;

    public LanguageUiTests(MediCareWebFactory factory) => _factory = factory;

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    private HttpClient NewBrowser() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    private static async Task<string> PageAsync(HttpClient browser, string url) =>
        WebUtility.HtmlDecode(await browser.GetStringAsync(url));

    private static Task<HttpResponseMessage> SwitchAsync(HttpClient browser, string culture, string returnUrl) =>
        browser.PostAsync("/Language/Set", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["culture"] = culture,
            ["returnUrl"] = returnUrl,
        }));

    [Fact]
    public async Task Site_opens_in_English_with_the_language_toggle()
    {
        var home = await PageAsync(NewBrowser(), "/");

        Assert.Contains("<html lang=\"en\" dir=\"ltr\">", home);
        Assert.Contains("Find Specialist", home);
        Assert.Contains("action=\"/Language/Set\"", home);
        Assert.Contains("العربية", home); // the toggle offers the other language
    }

    [Fact]
    public async Task Toggle_switches_to_Arabic_right_to_left_and_back()
    {
        var browser = NewBrowser();

        var toArabic = await SwitchAsync(browser, "ar-EG", "/Account/Login");
        Assert.Equal(HttpStatusCode.Redirect, toArabic.StatusCode);
        Assert.Equal("/Account/Login", toArabic.Headers.Location?.OriginalString);

        var login = await PageAsync(browser, "/Account/Login");
        Assert.Contains("<html lang=\"ar\" dir=\"rtl\">", login);
        Assert.Contains("تسجيل الدخول", login);
        Assert.Contains("data-val-required=\"البريد الإلكتروني مطلوب.\"", login); // client-side validation text
        Assert.Contains("English", login);

        // The choice is remembered on other pages.
        var doctors = await PageAsync(browser, "/Doctors");
        Assert.Contains("ابحث عن أخصائي", doctors);

        var toEnglish = await SwitchAsync(browser, "en-US", "/");
        Assert.Equal(HttpStatusCode.Redirect, toEnglish.StatusCode);
        Assert.Contains("<html lang=\"en\" dir=\"ltr\">", await PageAsync(browser, "/"));
    }

    [Fact]
    public async Task Server_messages_are_translated_in_Arabic()
    {
        var browser = NewBrowser();
        await SwitchAsync(browser, "ar-EG", "/");

        var html = await browser.GetStringAsync("/Account/Login");
        var token = WebUtility.HtmlDecode(TokenRegex().Match(html).Groups[1].Value);
        var response = await browser.PostAsync("/Account/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Email"] = "nobody@medicare.test",
            ["Password"] = "wrong-password",
            ["__RequestVerificationToken"] = token,
        }));

        var page = WebUtility.HtmlDecode(await response.Content.ReadAsStringAsync());
        Assert.Contains("البريد الإلكتروني أو كلمة المرور غير صحيحة.", page);
    }

    [Fact]
    public async Task Toggle_only_goes_back_to_pages_on_this_site()
    {
        var response = await SwitchAsync(NewBrowser(), "ar-EG", "https://example.com/");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
    }

    // Notifications are saved as text. Older ones kept the sender's language for the date
    // ("الاثنين 30 نوفمبر at 09:00"); the reader must still see one language only.
    [Theory]
    [InlineData("Mona Ali asked for Mon 30 Nov at 09:00. Confirm or reject it.")]
    [InlineData("Mona Ali asked for الاثنين 30 نوفمبر at 09:00. Confirm or reject it.")]
    public void Saved_notification_reads_in_one_language(string saved)
    {
        var l = _factory.Services.GetRequiredService<IStringLocalizer<SharedResource>>();

        Assert.Equal("Mona Ali asked for Mon 30 Nov at 09:00. Confirm or reject it.", InCulture("en-US", () => l.Translate(saved)));
        Assert.Equal("طلب Mona Ali موعدًا يوم الاثنين 30 نوفمبر الساعة 09:00. أكّده أو ارفضه.", InCulture("ar-EG", () => l.Translate(saved)));
    }

    private static string InCulture(string name, Func<string> action)
    {
        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            var culture = Lang.Cultures.First(c => c.Name == name);
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
            return action();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }
}

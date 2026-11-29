using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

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
}

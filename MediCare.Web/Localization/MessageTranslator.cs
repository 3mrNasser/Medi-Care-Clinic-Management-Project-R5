using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Localization;

namespace MediCare.Web.Localization;

/// <summary>
/// Translates messages that are built in English outside the views: TempData alerts, service errors
/// (MediCare.Services stays English so its tests and logs don't depend on the language) and saved
/// notifications. Fixed messages are looked up as they are; messages with names or dates in them
/// are matched against the patterns below and their values are put into the translated text.
/// </summary>
public static partial class MessageTranslator
{
    private static readonly string[] Days = { "Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat" };
    private static readonly string[] Months = { "Jan", "Feb", "Mar", "Apr", "May", "Jun", "Jul", "Aug", "Sep", "Oct", "Nov", "Dec" };
    private static readonly DateTimeFormatInfo ArabicNames = new CultureInfo(Lang.ArabicName).DateTimeFormat;

    // The day and month names a saved date can have: English, or Arabic (notifications sent before the date was
    // always written in English kept the sender's language, e.g. "الاثنين 30 نوفمبر at 09:00").
    private static readonly string[][] DayNames = { Days, ArabicNames.AbbreviatedDayNames, ArabicNames.DayNames };
    private static readonly string[][] MonthNames = { Months, ArabicNames.AbbreviatedMonthNames.Take(12).ToArray(), ArabicNames.MonthNames.Take(12).ToArray() };

    private static readonly string DayPattern = Alternatives(DayNames);
    private static readonly string MonthPattern = Alternatives(MonthNames);

    // A date written by AppointmentNotificationContext.When, e.g. "Sat 29 Nov at 10:30".
    private static readonly string When = $@"((?:{DayPattern}) \d{{1,2}} (?:{MonthPattern}) at \d{{1,2}}:\d{{2}})";
    private static readonly Regex WhenOnly = new($@"^({DayPattern}) (\d{{1,2}}) ({MonthPattern}) at (\d{{1,2}}:\d{{2}})$", RegexOptions.CultureInvariant);

    private static readonly (Regex Pattern, string Key)[] Patterns =
    {
        (Rx(@"A follow-up needs a completed visit with this doctor in the last (\d+) days\. Book an examination instead\."),
            "A follow-up needs a completed visit with this doctor in the last {0} days. Book an examination instead."),
        (Rx(@"You have (\d+) appointment\(s\) on that day\. Reject or reschedule them first\."),
            "You have {0} appointment(s) on that day. Reject or reschedule them first."),
        (Rx(@"(.+) is now a day off\."), "{0} is now a day off."),
        (Rx(@"A check after a visit with this doctor in the last (\d+) days \(half price\)\."),
            "A check after a visit with this doctor in the last {0} days (half price)."),

        // Notifications (saved in English when they were sent).
        (Rx($@"(.+) asked for {When}\. Confirm or reject it\."), "{0} asked for {1}. Confirm or reject it."),
        (Rx($@"(.+) moved their appointment to {When}\. It needs your confirmation\."), "{0} moved their appointment to {1}. It needs your confirmation."),
        (Rx($@"(.+) cancelled the appointment on {When}\."), "{0} cancelled the appointment on {1}."),
        (Rx($@"(.+) confirmed your appointment on {When}\."), "{0} confirmed your appointment on {1}."),
        (Rx($@"(.+) couldn't accept your appointment on {When}\. Please book another time\."), "{0} couldn't accept your appointment on {1}. Please book another time."),
        (Rx(@"Your visit with (.+) is done\. Your prescription and medical record will appear in your account\."),
            "Your visit with {0} is done. Your prescription and medical record will appear in your account."),
        (Rx($@"Reminder: you see (.+) on {When} at (.+)\."), "Reminder: you see {0} on {1} at {2}."),
        (Rx($@"Reminder: you see (.+) on {When}\."), "Reminder: you see {0} on {1}."),
        (Rx($@"Your appointment with (.+) on {When} was cancelled by the clinic\. Please book another time\."),
            "Your appointment with {0} on {1} was cancelled by the clinic. Please book another time."),
    };

    /// <summary>The message in the current language, or the message itself when there is no translation.</summary>
    public static string Translate(this IStringLocalizer l, string? message)
    {
        if (string.IsNullOrEmpty(message))
            return message ?? "";

        var exact = l[message];
        if (!exact.ResourceNotFound)
            return exact.Value;

        foreach (var (pattern, key) in Patterns)
        {
            var match = pattern.Match(message);
            if (!match.Success)
                continue;
            var args = match.Groups.Cast<Group>().Skip(1).Select(g => (object)LocalizeWhen(l, g.Value)).ToArray();
            return l[key, args].Value;
        }
        return message;
    }

    // A saved date ("Sat 29 Nov at 10:30", or with Arabic names) in the reader's language.
    private static string LocalizeWhen(IStringLocalizer l, string value)
    {
        var m = WhenOnly.Match(value);
        if (!m.Success)
            return value;
        var day = IndexIn(DayNames, m.Groups[1].Value);
        var month = IndexIn(MonthNames, m.Groups[3].Value);
        if (day < 0 || month < 0)
            return value;
        if (!Lang.IsArabic)
            return $"{Days[day]} {m.Groups[2].Value} {Months[month]} at {m.Groups[4].Value}";
        var names = CultureInfo.CurrentCulture.DateTimeFormat;
        return l["{0} {1} {2} at {3}", names.DayNames[day], m.Groups[2].Value, names.MonthNames[month], m.Groups[4].Value].Value;
    }

    private static int IndexIn(string[][] lists, string name) =>
        lists.Select(list => Array.IndexOf(list, name)).FirstOrDefault(i => i >= 0, -1);

    private static string Alternatives(string[][] lists) =>
        string.Join("|", lists.SelectMany(n => n).Where(n => n.Length > 0).Distinct().OrderByDescending(n => n.Length).Select(Regex.Escape));

    private static Regex Rx(string pattern) => new("^" + pattern + "$", RegexOptions.CultureInvariant | RegexOptions.Singleline);

}

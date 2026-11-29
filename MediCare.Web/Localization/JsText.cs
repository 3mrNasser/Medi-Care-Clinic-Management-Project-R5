using Microsoft.Extensions.Localization;

namespace MediCare.Web.Localization;

/// <summary>Strings used by wwwroot/js (vitala.js, vitala-charts.js). The layout sends their translations to the
/// page as window.vtText, and the scripts look them up with vtT('English text').</summary>
public static class JsText
{
    private static readonly string[] Keys =
    {
        "Enter the 4-digit code.", "The calendar could not be loaded.", "Today", "Week", "Day", "Month",
        "Light mode", "Dark mode", "Switch to light mode", "Switch to dark mode", "{0} unread", "View", "Dismiss",
        "Pending", "Confirmed", "Rejected", "Cancelled", "Completed", "No-show",
        "All appointments", "Cancelled / rejected", "Revenue (EGP)", "Appointments", "Patients", "New patients",
        "Male", "Female", "Not set", "Under 18",
        "New appointment request", "Appointment rescheduled", "Appointment cancelled", "Appointment confirmed",
        "Appointment not accepted", "Visit completed", "Appointment reminder", "Appointment cancelled by the clinic",
    };

    /// <summary>English text → Arabic text, for the keys that have a translation in the current language.</summary>
    public static Dictionary<string, string> For(IStringLocalizer l) =>
        Keys.Select(k => l[k]).Where(s => !s.ResourceNotFound).ToDictionary(s => s.Name, s => s.Value);
}

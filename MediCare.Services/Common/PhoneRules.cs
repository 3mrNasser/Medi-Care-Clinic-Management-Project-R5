using System.Text.RegularExpressions;

namespace MediCare.Services.Common;

/// <summary>Mobile number check shared by sign-up and the patient profile.</summary>
public static partial class PhoneRules
{
    /// <summary>Digits and spaces, optionally starting with +, 8–20 characters (e.g. 01001234567 or +201001234567).</summary>
    public static bool IsValid(string phone) => PhoneRegex().IsMatch(phone);

    [GeneratedRegex(@"^\+?[0-9 ]{8,20}$")]
    private static partial Regex PhoneRegex();
}

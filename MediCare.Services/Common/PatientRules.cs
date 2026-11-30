namespace MediCare.Services.Common;

/// <summary>Patient detail checks shared by sign-up and the patient profile.</summary>
public static class PatientRules
{
    public static readonly string[] Genders = { "Male", "Female" };

    public static bool IsValidGender(string? gender) => gender is not null && Genders.Contains(gender);

    /// <summary>Not in the future and not before 1900.</summary>
    public static bool IsValidDateOfBirth(DateOnly dob) => dob <= ClinicClock.Today && dob.Year >= 1900;
}

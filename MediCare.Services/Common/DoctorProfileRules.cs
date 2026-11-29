using MediCare.Services.DTOs;

namespace MediCare.Services.Common;

/// <summary>Shared checks for the doctor's profile and photo, used at sign-up and on the profile page.</summary>
public static class DoctorProfileRules
{
    public const int MaxPhotoBytes = 2 * 1024 * 1024;

    /// <summary>Trims the input and returns an error message, or null when it's valid.</summary>
    public static string? Validate(DoctorProfileInput input) => ValidateField(input)?.Message;

    /// <summary>Like <see cref="Validate"/>, but also names the field that is wrong, so a form can show the error under it.</summary>
    public static (string Field, string Message)? ValidateField(DoctorProfileInput input)
    {
        input.Specialty = (input.Specialty ?? "").Trim();
        input.ClinicAddress = (input.ClinicAddress ?? "").Trim();
        input.ClinicPhone = string.IsNullOrWhiteSpace(input.ClinicPhone) ? null : input.ClinicPhone.Trim();
        input.Bio = string.IsNullOrWhiteSpace(input.Bio) ? null : input.Bio.Trim();

        if (input.Specialty.Length == 0) return ("Specialty", "Specialty is required.");
        if (input.Specialty.Length > 100) return ("Specialty", "Specialty must be 100 characters or fewer.");
        if (input.ClinicAddress.Length == 0) return ("ClinicAddress", "Clinic address is required.");
        if (input.ClinicAddress.Length > 250) return ("ClinicAddress", "Clinic address must be 250 characters or fewer.");
        if (input.ConsultationFee <= 0 || input.ConsultationFee > 100000) return ("ConsultationFee", "Enter a consultation fee between 1 and 100,000 EGP.");
        if (input.ClinicPhone is { } phone && (phone.Length > 30 || !phone.All(c => char.IsDigit(c) || "+- ()".Contains(c))))
            return ("ClinicPhone", "Enter a valid clinic phone number.");
        if (input.YearsOfExperience is < 0 or > 70) return ("YearsOfExperience", "Years of experience must be between 0 and 70.");
        if (input.Bio is { Length: > 1000 }) return ("Bio", "About you must be 1000 characters or fewer.");
        return null;
    }

    /// <summary>Checks a photo by its real bytes (not the browser's file type). Returns the content type, or an error.</summary>
    public static (string? ContentType, string? Error) CheckPhoto(byte[]? content)
    {
        if (content is null || content.Length == 0) return (null, "Choose a photo to upload.");
        if (content.Length > MaxPhotoBytes) return (null, "The photo must be 2 MB or smaller.");

        if (content.Length > 3 && content[0] == 0xFF && content[1] == 0xD8 && content[2] == 0xFF) return ("image/jpeg", null);
        if (content.Length > 8 && content[0] == 0x89 && content[1] == 0x50 && content[2] == 0x4E && content[3] == 0x47) return ("image/png", null);
        if (content.Length > 12 && content[0] == 'R' && content[1] == 'I' && content[2] == 'F' && content[3] == 'F'
            && content[8] == 'W' && content[9] == 'E' && content[10] == 'B' && content[11] == 'P') return ("image/webp", null);

        return (null, "The photo must be a JPG, PNG or WebP image.");
    }
}

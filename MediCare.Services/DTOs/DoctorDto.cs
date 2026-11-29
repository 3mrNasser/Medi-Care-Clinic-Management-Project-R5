namespace MediCare.Services.DTOs;

public class DoctorDto
{
    public int Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string Specialty { get; set; } = string.Empty;
    public string ClinicAddress { get; set; } = string.Empty;
    public decimal ConsultationFee { get; set; }
    public bool IsApproved { get; set; }
    /// <summary>Blocked by the admin: can't sign in and is hidden from patients.</summary>
    public bool IsBlocked { get; set; }
    public string Email { get; set; } = string.Empty;

    public string? Bio { get; set; }
    public int? YearsOfExperience { get; set; }
    public string? ClinicPhone { get; set; }

    /// <summary>Ticks of the last photo change, or null when the doctor has no photo. Used in the photo URL.</summary>
    public long? PhotoVersion { get; set; }
    public bool HasPhoto => PhotoVersion is not null;

    /// <summary>Average patient rating (1-5), or null when nobody has rated yet.</summary>
    public double? AverageRating { get; set; }
    public int ReviewCount { get; set; }
}

/// <summary>The profile fields a doctor fills in at sign-up and on the My profile page.</summary>
public class DoctorProfileInput
{
    public string Specialty { get; set; } = string.Empty;
    public string ClinicAddress { get; set; } = string.Empty;
    public decimal ConsultationFee { get; set; }
    public string? ClinicPhone { get; set; }
    public int? YearsOfExperience { get; set; }
    public string? Bio { get; set; }
}

/// <summary>A patient's rating of a visit, as shown on the doctor's page.</summary>
public class ReviewDto
{
    public int Id { get; set; }
    public int AppointmentId { get; set; }
    public string PatientName { get; set; } = string.Empty;
    public int Rating { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAtUtc { get; set; }
}

namespace MediCare.Data.Entities;

public class DoctorProfile
{
    public int Id { get; set; }
    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;
    public string Specialty { get; set; } = string.Empty;
    public string ClinicAddress { get; set; } = string.Empty;
    public decimal ConsultationFee { get; set; }
    public bool IsApproved { get; set; }

    // Shown to patients on the search card and the booking page.
    public string? Bio { get; set; }
    public int? YearsOfExperience { get; set; }
    public string? ClinicPhone { get; set; }

    // Set when the doctor has a photo (stored in DoctorPhotos); also used as a cache-busting version in the photo URL.
    public DateTime? PhotoUpdatedAtUtc { get; set; }
}

// The doctor's profile photo, kept in the database (small, survives redeploys of the shared host).
// Separate table so listing doctors never loads the image bytes.
public class DoctorPhoto
{
    public int DoctorProfileId { get; set; }
    public DoctorProfile DoctorProfile { get; set; } = null!;
    public byte[] Content { get; set; } = Array.Empty<byte>();
    public string ContentType { get; set; } = "image/jpeg";
}

// A patient's rating (1-5 stars) of a completed visit. One review per appointment.
public class DoctorReview
{
    public int Id { get; set; }

    public int AppointmentId { get; set; }
    public Appointment Appointment { get; set; } = null!;

    public int DoctorProfileId { get; set; }
    public DoctorProfile DoctorProfile { get; set; } = null!;

    public string PatientId { get; set; } = string.Empty;
    public ApplicationUser Patient { get; set; } = null!;

    public int Rating { get; set; }
    public string? Comment { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}
using MediCare.Services.Common;
using MediCare.Services.DTOs;

namespace MediCare.Services.Interfaces;

/// <summary>Doctor profiles: search for patients, the doctor's own profile, and approval by the admin.</summary>
public interface IDoctorService
{
    /// <summary>Approved doctors filtered by specialty, name and location (each filter optional).</summary>
    Task<IEnumerable<DoctorDto>> SearchAsync(string? specialty, string? name, string? location);

    /// <summary>The doctor profile id for an Identity user, or <c>null</c> if the user isn't a doctor.</summary>
    Task<int?> GetDoctorIdByUserIdAsync(string userId);

    /// <summary>One doctor (any approval state), e.g. for the booking page header or the doctor's own profile.</summary>
    Task<DoctorDto?> GetByIdAsync(int doctorId);

    /// <summary>The doctor edits their profile (specialty, clinic, fee, phone, experience, bio). Doesn't remove an approval.</summary>
    Task<ServiceResult> UpdateProfileAsync(int doctorId, DoctorProfileInput input);

    /// <summary>Saves the doctor's photo (JPG, PNG or WebP, up to 2 MB, checked by its bytes).</summary>
    Task<ServiceResult> SetPhotoAsync(int doctorId, byte[] content);

    /// <summary>Removes the doctor's photo (initials are shown instead).</summary>
    Task<ServiceResult> RemovePhotoAsync(int doctorId);

    /// <summary>The doctor's photo, or null when there is none.</summary>
    Task<(byte[] Content, string ContentType)?> GetPhotoAsync(int doctorId);

    /// <summary>Admin: every doctor, approved or not.</summary>
    Task<IEnumerable<DoctorDto>> GetAllAsync();

    /// <summary>Admin: approves a doctor (they appear in search and can be booked) or removes the approval.</summary>
    Task<ServiceResult> SetApprovalAsync(int doctorId, bool approved);
}

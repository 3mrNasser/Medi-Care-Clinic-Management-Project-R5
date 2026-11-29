using MediCare.Data.Entities;
using MediCare.Data.Repositories.Interfaces;
using MediCare.Services.Common;
using MediCare.Services.DTOs;
using MediCare.Services.Interfaces;

namespace MediCare.Services.Implementations;

/// <summary>Implements <see cref="IDoctorService"/>; see the interface for what each member does.</summary>
public class DoctorService : IDoctorService
{
    private readonly IUnitOfWork _unitOfWork;

    public DoctorService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<IEnumerable<DoctorDto>> SearchAsync(string? specialty, string? name, string? location)
    {
        var doctors = await _unitOfWork.Doctors.FindAsync(
            d => d.IsApproved
                 && (string.IsNullOrEmpty(specialty) || d.Specialty == specialty)
                 && (string.IsNullOrEmpty(name) || d.User.FullName.Contains(name))
                 && (string.IsNullOrEmpty(location) || d.ClinicAddress.Contains(location)),
            d => d.User);

        return await WithRatingsAsync(doctors.Select(ToDto).ToList());
    }

    public async Task<int?> GetDoctorIdByUserIdAsync(string userId)
    {
        var found = await _unitOfWork.Doctors.FindAsync(d => d.UserId == userId);
        return found.FirstOrDefault()?.Id;
    }

    public async Task<DoctorDto?> GetByIdAsync(int doctorId)
    {
        var found = await _unitOfWork.Doctors.FindAsync(d => d.Id == doctorId, d => d.User);
        var doctor = found.FirstOrDefault();
        return doctor == null ? null : (await WithRatingsAsync(new List<DoctorDto> { ToDto(doctor) }))[0];
    }

    public async Task<ServiceResult> UpdateProfileAsync(int doctorId, DoctorProfileInput input)
    {
        var error = DoctorProfileRules.Validate(input);
        if (error != null)
            return ServiceResult.Fail(error);

        var doctor = await _unitOfWork.Doctors.GetByIdAsync(doctorId);
        if (doctor == null)
            return ServiceResult.Fail("Doctor not found.");

        Apply(doctor, input);
        _unitOfWork.Doctors.Update(doctor);
        await _unitOfWork.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    /// <summary>Copies validated profile fields onto the entity (also used at sign-up).</summary>
    public static void Apply(MediCare.Data.Entities.DoctorProfile doctor, DoctorProfileInput input)
    {
        doctor.Specialty = input.Specialty;
        doctor.ClinicAddress = input.ClinicAddress;
        doctor.ConsultationFee = input.ConsultationFee;
        doctor.ClinicPhone = input.ClinicPhone;
        doctor.YearsOfExperience = input.YearsOfExperience;
        doctor.Bio = input.Bio;
    }

    public async Task<ServiceResult> SetPhotoAsync(int doctorId, byte[] content)
    {
        var (contentType, error) = DoctorProfileRules.CheckPhoto(content);
        if (error != null)
            return ServiceResult.Fail(error);

        var doctor = await _unitOfWork.Doctors.GetByIdAsync(doctorId);
        if (doctor == null)
            return ServiceResult.Fail("Doctor not found.");

        var photo = await _unitOfWork.DoctorPhotos.GetByIdAsync(doctorId);
        if (photo == null)
            await _unitOfWork.DoctorPhotos.AddAsync(new DoctorPhoto { DoctorProfileId = doctorId, Content = content, ContentType = contentType! });
        else
        {
            photo.Content = content;
            photo.ContentType = contentType!;
            _unitOfWork.DoctorPhotos.Update(photo);
        }

        doctor.PhotoUpdatedAtUtc = DateTime.UtcNow;
        _unitOfWork.Doctors.Update(doctor);
        await _unitOfWork.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RemovePhotoAsync(int doctorId)
    {
        var doctor = await _unitOfWork.Doctors.GetByIdAsync(doctorId);
        if (doctor == null)
            return ServiceResult.Fail("Doctor not found.");

        var photo = await _unitOfWork.DoctorPhotos.GetByIdAsync(doctorId);
        if (photo != null)
            _unitOfWork.DoctorPhotos.Remove(photo);
        doctor.PhotoUpdatedAtUtc = null;
        _unitOfWork.Doctors.Update(doctor);
        await _unitOfWork.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<(byte[] Content, string ContentType)?> GetPhotoAsync(int doctorId)
    {
        var photo = await _unitOfWork.DoctorPhotos.GetByIdAsync(doctorId);
        return photo == null ? null : (photo.Content, photo.ContentType);
    }

    public async Task<IEnumerable<DoctorDto>> GetAllAsync()
    {
        var doctors = await _unitOfWork.Doctors.FindAsync(d => true, d => d.User);
        return await WithRatingsAsync(doctors
            .Select(ToDto)
            .OrderBy(d => d.IsBlocked ? 2 : d.IsApproved ? 1 : 0)   // pending first, blocked last
            .ThenBy(d => d.FullName)
            .ToList());
    }

    public async Task<ServiceResult> SetApprovalAsync(int doctorId, bool approved)
    {
        var doctor = await _unitOfWork.Doctors.GetByIdAsync(doctorId);
        if (doctor == null)
            return ServiceResult.Fail("Doctor not found.");

        // A doctor can only be listed for booking once the profile is complete.
        if (approved && (string.IsNullOrWhiteSpace(doctor.Specialty) || string.IsNullOrWhiteSpace(doctor.ClinicAddress)))
            return ServiceResult.Fail("This doctor hasn't completed the profile yet (specialty and clinic address).");

        doctor.IsApproved = approved;
        _unitOfWork.Doctors.Update(doctor);
        await _unitOfWork.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    private static DoctorDto ToDto(DoctorProfile d) => new()
    {
        Id = d.Id,
        FullName = d.User.FullName,
        Email = d.User.Email ?? string.Empty,
        Specialty = d.Specialty,
        ClinicAddress = d.ClinicAddress,
        ConsultationFee = d.ConsultationFee,
        IsApproved = d.IsApproved,
        IsBlocked = d.User.LockoutEnd is { } end && end > DateTimeOffset.UtcNow,
        Bio = d.Bio,
        YearsOfExperience = d.YearsOfExperience,
        ClinicPhone = d.ClinicPhone,
        PhotoVersion = d.PhotoUpdatedAtUtc?.Ticks
    };

    // Adds the average rating and number of reviews to each doctor (one query for the whole list).
    private async Task<List<DoctorDto>> WithRatingsAsync(List<DoctorDto> doctors)
    {
        if (doctors.Count == 0)
            return doctors;

        var ids = doctors.Select(d => d.Id).ToList();
        var reviews = await _unitOfWork.Reviews.FindAsync(r => ids.Contains(r.DoctorProfileId));
        var byDoctor = reviews.GroupBy(r => r.DoctorProfileId)
            .ToDictionary(g => g.Key, g => (Avg: g.Average(r => r.Rating), Count: g.Count()));

        foreach (var d in doctors)
        {
            if (byDoctor.TryGetValue(d.Id, out var stats))
            {
                d.AverageRating = Math.Round(stats.Avg, 1);
                d.ReviewCount = stats.Count;
            }
        }
        return doctors;
    }
}
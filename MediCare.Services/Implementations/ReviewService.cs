using MediCare.Data.Entities;
using MediCare.Data.Enums;
using MediCare.Data.Repositories.Interfaces;
using MediCare.Services.Common;
using MediCare.Services.DTOs;
using MediCare.Services.Interfaces;

namespace MediCare.Services.Implementations;

/// <summary>Implements <see cref="IReviewService"/>; see the interface for what each member does.</summary>
public class ReviewService : IReviewService
{
    private readonly IUnitOfWork _unitOfWork;

    public ReviewService(IUnitOfWork unitOfWork)
    {
        _unitOfWork = unitOfWork;
    }

    public async Task<ServiceResult> AddAsync(string patientId, int appointmentId, int rating, string? comment)
    {
        if (rating is < 1 or > 5)
            return ServiceResult.Fail("Choose a rating from 1 to 5 stars.");

        comment = string.IsNullOrWhiteSpace(comment) ? null : comment.Trim();
        if (comment is { Length: > 500 })
            return ServiceResult.Fail("Your comment must be 500 characters or fewer.");

        var appointment = await _unitOfWork.Appointments.GetByIdAsync(appointmentId);
        if (appointment == null || appointment.PatientId != patientId)
            return ServiceResult.Fail("Appointment not found.");
        if (appointment.Status != AppointmentStatus.Completed)
            return ServiceResult.Fail("You can rate a visit after it is completed.");
        if ((await _unitOfWork.Reviews.FindAsync(r => r.AppointmentId == appointmentId)).Any())
            return ServiceResult.Fail("You already rated this visit.");

        await _unitOfWork.Reviews.AddAsync(new DoctorReview
        {
            AppointmentId = appointmentId,
            DoctorProfileId = appointment.DoctorProfileId,
            PatientId = patientId,
            Rating = rating,
            Comment = comment
        });
        await _unitOfWork.SaveChangesAsync();
        return ServiceResult.Ok();
    }

    public async Task<IReadOnlyList<ReviewDto>> GetForDoctorAsync(int doctorId, int take = 20)
    {
        var reviews = await _unitOfWork.Reviews.FindAsync(r => r.DoctorProfileId == doctorId, r => r.Patient);
        return reviews
            .OrderByDescending(r => r.CreatedAtUtc)
            .Take(take)
            .Select(r => new ReviewDto
            {
                Id = r.Id,
                AppointmentId = r.AppointmentId,
                PatientName = ShortName(r.Patient.FullName),
                Rating = r.Rating,
                Comment = r.Comment,
                CreatedAtUtc = r.CreatedAtUtc
            })
            .ToList();
    }

    public async Task<IReadOnlyDictionary<int, int>> GetPatientRatingsAsync(string patientId)
    {
        var reviews = await _unitOfWork.Reviews.FindAsync(r => r.PatientId == patientId);
        return reviews.ToDictionary(r => r.AppointmentId, r => r.Rating);
    }

    // "Mohamed Ali Salem" → "Mohamed A." so reviews don't show a patient's full name.
    private static string ShortName(string fullName)
    {
        var parts = (fullName ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length switch
        {
            0 => "Patient",
            1 => parts[0],
            _ => $"{parts[0]} {char.ToUpperInvariant(parts[1][0])}."
        };
    }
}

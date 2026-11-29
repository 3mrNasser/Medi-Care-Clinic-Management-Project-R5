using MediCare.Services.Common;
using MediCare.Services.DTOs;

namespace MediCare.Services.Interfaces;

/// <summary>Patients rate their completed visits (1-5 stars, optional comment); everyone can read a doctor's reviews.</summary>
public interface IReviewService
{
    /// <summary>
    /// Rates a visit. Only the patient of that appointment, only once it is Completed, and only once per appointment.
    /// </summary>
    Task<ServiceResult> AddAsync(string patientId, int appointmentId, int rating, string? comment);

    /// <summary>A doctor's reviews, newest first.</summary>
    Task<IReadOnlyList<ReviewDto>> GetForDoctorAsync(int doctorId, int take = 20);

    /// <summary>The patient's ratings keyed by appointment id, to show "You rated ★4" or the rate form.</summary>
    Task<IReadOnlyDictionary<int, int>> GetPatientRatingsAsync(string patientId);
}

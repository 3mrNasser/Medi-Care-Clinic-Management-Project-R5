using MediCare.Data.Enums;
using MediCare.Services.DTOs;

namespace MediCare.Services.Interfaces;

/// <summary>The admin's activity log: records who did what, and lists it with filters.</summary>
public interface IActivityLogService
{
    /// <summary>
    /// Adds one line. Never throws: a logging problem must not break the action that was logged.
    /// </summary>
    Task LogAsync(string? userId, string userName, string? role, ActivityAction action, string? subject);

    /// <summary>Short text for an appointment: "Patient → Doctor · 2026-12-03 10:00" (null if not found).</summary>
    Task<string?> DescribeAppointmentAsync(int appointmentId);

    /// <summary>The doctor's name (null if not found).</summary>
    Task<string?> DescribeDoctorAsync(int doctorId);

    /// <summary>The user's name and email (null if not found).</summary>
    Task<string?> DescribeUserAsync(string userId);

    /// <summary>The specialization's name (null if not found).</summary>
    Task<string?> DescribeSpecializationAsync(int specializationId);

    /// <summary>
    /// Newest first, filtered by action, date range (Egypt time, both days included) and text in the user or subject.
    /// At most <paramref name="take"/> lines.
    /// </summary>
    Task<IReadOnlyList<ActivityLogDto>> GetAsync(ActivityAction? action, DateOnly from, DateOnly to, string? search, int take = 500);
}

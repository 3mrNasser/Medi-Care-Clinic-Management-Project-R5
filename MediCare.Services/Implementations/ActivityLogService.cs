using MediCare.Data.Entities;
using MediCare.Data.Enums;
using MediCare.Data.Repositories.Interfaces;
using MediCare.Services.Common;
using MediCare.Services.DTOs;
using MediCare.Services.Interfaces;
using Microsoft.Extensions.Logging;

namespace MediCare.Services.Implementations;

/// <summary>Implements <see cref="IActivityLogService"/>; see the interface for what each member does.</summary>
public class ActivityLogService : IActivityLogService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<ActivityLogService> _logger;

    public ActivityLogService(IUnitOfWork unitOfWork, ILogger<ActivityLogService> logger)
    {
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task LogAsync(string? userId, string userName, string? role, ActivityAction action, string? subject)
    {
        var entry = new ActivityLog
        {
            UserId = userId,
            UserName = Cut(string.IsNullOrWhiteSpace(userName) ? "—" : userName.Trim(), 256),
            Role = Cut(role ?? "", 20),
            Action = action,
            Subject = string.IsNullOrWhiteSpace(subject) ? null : Cut(subject.Trim(), 500)
        };
        try
        {
            await _unitOfWork.ActivityLogs.AddAsync(entry);
            await _unitOfWork.SaveChangesAsync();
        }
        catch (Exception ex)
        {
            _unitOfWork.ActivityLogs.Remove(entry); // don't let a later save retry it
            _logger.LogWarning(ex, "Could not write the activity log ({Action}).", action);
        }
    }

    public async Task<string?> DescribeAppointmentAsync(int appointmentId)
    {
        var a = (await _unitOfWork.Appointments.FindAsync(x => x.Id == appointmentId, x => x.Patient, x => x.DoctorProfile.User)).FirstOrDefault();
        return a is null ? null : $"{a.Patient.FullName} → {a.DoctorProfile.User.FullName} · {a.AppointmentDate:yyyy-MM-dd} {a.StartTime:HH:mm}";
    }

    public async Task<string?> DescribeDoctorAsync(int doctorId) =>
        (await _unitOfWork.Doctors.FindAsync(d => d.Id == doctorId, d => d.User)).FirstOrDefault()?.User.FullName;

    public async Task<string?> DescribeUserAsync(string userId)
    {
        var u = (await _unitOfWork.Users.FindAsync(x => x.Id == userId)).FirstOrDefault();
        return u is null ? null : $"{u.FullName} ({u.Email})";
    }

    public async Task<string?> DescribeSpecializationAsync(int specializationId) =>
        (await _unitOfWork.Specializations.GetByIdAsync(specializationId))?.Name;

    public async Task<IReadOnlyList<ActivityLogDto>> GetAsync(ActivityAction? action, DateOnly from, DateOnly to, string? search, int take = 500)
    {
        if (to < from) (from, to) = (to, from);
        var fromUtc = ClinicClock.ToUtc(from.ToDateTime(TimeOnly.MinValue));
        var toUtc = ClinicClock.ToUtc(to.AddDays(1).ToDateTime(TimeOnly.MinValue));

        var items = await _unitOfWork.ActivityLogs.FindAsync(l => l.CreatedAtUtc >= fromUtc && l.CreatedAtUtc < toUtc
                                                                 && (action == null || l.Action == action));
        var term = search?.Trim();
        return items
            .Where(l => string.IsNullOrEmpty(term)
                        || l.UserName.Contains(term, StringComparison.OrdinalIgnoreCase)
                        || (l.Subject ?? "").Contains(term, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(l => l.CreatedAtUtc).ThenByDescending(l => l.Id)
            .Take(take)
            .Select(l => new ActivityLogDto
            {
                Id = l.Id,
                When = ClinicClock.ToClinicTime(l.CreatedAtUtc),
                UserName = l.UserName,
                Role = l.Role,
                Action = l.Action,
                Subject = l.Subject
            }).ToList();
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];
}

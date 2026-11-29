using MediCare.Data.Entities;
using MediCare.Data.Enums;
using MediCare.Data.Repositories.Interfaces;
using MediCare.Services.Appointments;
using MediCare.Services.Common;
using MediCare.Services.DTOs;
using MediCare.Services.Interfaces;
using Microsoft.EntityFrameworkCore;

namespace MediCare.Services.Implementations;

/// <summary>Implements <see cref="IAppointmentService"/>; see the interface for what each member does.</summary>
public class AppointmentService : IAppointmentService
{
    private readonly IUnitOfWork _unitOfWork;
    private readonly INotificationService _notifications;

    public AppointmentService(IUnitOfWork unitOfWork, INotificationService notifications)
    {
        _unitOfWork = unitOfWork;
        _notifications = notifications;
    }

    public async Task<IEnumerable<TimeOnly>> GetAvailableTimesAsync(int doctorId, DateOnly date)
    {
        var now = ClinicClock.Now;
        var today = DateOnly.FromDateTime(now);
        if (date < today)
            return Enumerable.Empty<TimeOnly>();

        var doctors = await _unitOfWork.Doctors.FindAsync(d => d.Id == doctorId && d.IsApproved);
        if (!doctors.Any())
            return Enumerable.Empty<TimeOnly>();

        // Day off (vacation): no times at all.
        if ((await _unitOfWork.TimeOffs.FindAsync(t => t.DoctorProfileId == doctorId && t.Date == date)).Any())
            return Enumerable.Empty<TimeOnly>();

        var slots = await _unitOfWork.Slots.FindAsync(s =>
            s.DoctorProfileId == doctorId && s.DayOfWeek == date.DayOfWeek);

        var booked = await _unitOfWork.Appointments.FindAsync(a =>
            a.DoctorProfileId == doctorId
            && a.AppointmentDate == date
            && (a.Status == AppointmentStatus.Pending || a.Status == AppointmentStatus.Confirmed));

        var bookedTimes = booked.Select(a => a.StartTime).ToHashSet();

        var step = TimeSpan.FromMinutes(BookingRules.AppointmentMinutes);
        var result = new List<TimeOnly>();

        foreach (var slot in slots)
        {
            var current = slot.StartTime.ToTimeSpan();
            var end = slot.EndTime.ToTimeSpan();

            while (current + step <= end)
            {
                var time = TimeOnly.FromTimeSpan(current);
                var isPast = date == today && time <= TimeOnly.FromDateTime(now);
                if (!bookedTimes.Contains(time) && !isPast)
                    result.Add(time);

                current += step;
            }
        }

        return result.OrderBy(t => t);
    }

    public async Task<DateOnly?> GetNextAvailableDateAsync(int doctorId, DateOnly from, int maxDays = 60)
    {
        var today = ClinicClock.Today;
        if (from < today)
            from = today;

        // No weekly hours at all → nothing to find; skip the day-by-day search.
        var workingDays = (await _unitOfWork.Slots.FindAsync(s => s.DoctorProfileId == doctorId))
            .Select(s => s.DayOfWeek).ToHashSet();
        if (workingDays.Count == 0)
            return null;

        for (var i = 0; i < maxDays; i++)
        {
            var day = from.AddDays(i);
            if (workingDays.Contains(day.DayOfWeek) && (await GetAvailableTimesAsync(doctorId, day)).Any())
                return day;
        }
        return null;
    }

    public async Task<ServiceResult> BookAsync(
    string patientId, int doctorId, DateOnly date, TimeOnly time, string? reason,
    AppointmentType type = AppointmentType.FirstVisit)
    {
        if (reason is { Length: > 500 })
            return ServiceResult.Fail("Reason is too long (maximum 500 characters).");

        // Factory Pattern: the visit type brings its own rule (e.g. a follow-up needs an earlier completed visit).
        if (!Enum.IsDefined(type))
            return ServiceResult.Fail("Choose a visit type.");
        var kind = AppointmentFactory.Create(type);
        var pastVisits = (await _unitOfWork.Appointments.FindAsync(a => a.PatientId == patientId && a.DoctorProfileId == doctorId)).ToList();
        var rule = kind.Validate(new AppointmentBookingContext(patientId, doctorId, date, pastVisits));
        if (!rule.Success)
            return rule;

        var available = await GetAvailableTimesAsync(doctorId, date);
        if (!available.Contains(time))
            return ServiceResult.Fail("This time is not available.");

        var step = TimeSpan.FromMinutes(BookingRules.AppointmentMinutes);
        var slots = await _unitOfWork.Slots.FindAsync(s =>
            s.DoctorProfileId == doctorId && s.DayOfWeek == date.DayOfWeek);

        var slot = slots.FirstOrDefault(s =>
            time >= s.StartTime && time.ToTimeSpan() + step <= s.EndTime.ToTimeSpan());

        if (slot is null)
            return ServiceResult.Fail("This time is not available.");

        var appointment = AppointmentFactory.Build(kind, patientId, doctorId, slot.Id, date, time, reason);
        await _unitOfWork.Appointments.AddAsync(appointment);
        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            var stillAvailable = await GetAvailableTimesAsync(doctorId, date);
            if (!stillAvailable.Contains(time))
                return ServiceResult.Fail("This time was just booked by someone else.");

            throw;
        }

        await _notifications.NotifyAsync(appointment.Id, NotificationType.AppointmentBooked);
        return ServiceResult.Ok();
    }

    public Task<ServiceResult> ConfirmAsync(int doctorId, int appointmentId)
    => RespondAsync(doctorId, appointmentId, AppointmentStatus.Confirmed);

    public Task<ServiceResult> RejectAsync(int doctorId, int appointmentId)
        => RespondAsync(doctorId, appointmentId, AppointmentStatus.Rejected);

    public Task<ServiceResult> CompleteAsync(int doctorId, int appointmentId)
    => FinishAsync(doctorId, appointmentId, AppointmentStatus.Completed);

    public Task<ServiceResult> MarkNoShowAsync(int doctorId, int appointmentId)
        => FinishAsync(doctorId, appointmentId, AppointmentStatus.NoShow);

    private async Task<ServiceResult> FinishAsync(
        int doctorId, int appointmentId, AppointmentStatus newStatus)
    {
        var appointment = await _unitOfWork.Appointments.GetByIdAsync(appointmentId);
        if (appointment is null || appointment.DoctorProfileId != doctorId)
            return ServiceResult.Fail("Appointment not found.");

        if (appointment.Status != AppointmentStatus.Confirmed)
            return ServiceResult.Fail("Only confirmed appointments can be completed or marked as no-show.");

        if (!HasPassed(appointment))
            return ServiceResult.Fail("The appointment time has not arrived yet.");

        appointment.Status = newStatus;
        _unitOfWork.Appointments.Update(appointment);
        await _unitOfWork.SaveChangesAsync();

        if (newStatus == AppointmentStatus.Completed)
            await _notifications.NotifyAsync(appointment.Id, NotificationType.AppointmentCompleted);
        return ServiceResult.Ok();
    }

    public async Task<IEnumerable<AppointmentDto>> GetDoctorAppointmentsAsync(int doctorId)
    {
        var appointments = await _unitOfWork.Appointments.FindAsync(
            a => a.DoctorProfileId == doctorId,
            a => a.Patient);

        return appointments
            .OrderBy(a => a.AppointmentDate)
            .ThenBy(a => a.StartTime)
            .Select(a => new AppointmentDto
            {
                Id = a.Id,
                PatientName = a.Patient.FullName,
                PatientId = a.PatientId,
                Date = a.AppointmentDate,
                StartTime = a.StartTime,
                Status = a.Status,
                Reason = a.ReasonForVisit,
                Type = a.Type,
                TypeName = AppointmentFactory.Create(a.Type).DisplayName
            });
    }

    public async Task<ServiceResult> CancelAsync(string patientId, int appointmentId)
    {
        var appointment = await _unitOfWork.Appointments.GetByIdAsync(appointmentId);
        if (appointment is null || appointment.PatientId != patientId)
            return ServiceResult.Fail("Appointment not found.");

        if (appointment.Status != AppointmentStatus.Pending
            && appointment.Status != AppointmentStatus.Confirmed)
            return ServiceResult.Fail("This appointment cannot be cancelled.");

        if (HasPassed(appointment))
            return ServiceResult.Fail("This appointment time has already passed.");

        appointment.Status = AppointmentStatus.Cancelled;
        _unitOfWork.Appointments.Update(appointment);
        await _unitOfWork.SaveChangesAsync();

        await _notifications.NotifyAsync(appointment.Id, NotificationType.AppointmentCancelled);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RescheduleAsync(
    string patientId, int appointmentId, DateOnly newDate, TimeOnly newTime)
    {
        var appointment = await _unitOfWork.Appointments.GetByIdAsync(appointmentId);
        if (appointment is null || appointment.PatientId != patientId)
            return ServiceResult.Fail("Appointment not found.");

        if (appointment.Status != AppointmentStatus.Pending
            && appointment.Status != AppointmentStatus.Confirmed)
            return ServiceResult.Fail("This appointment cannot be rescheduled.");

        if (HasPassed(appointment))
            return ServiceResult.Fail("This appointment time has already passed.");

        if (appointment.AppointmentDate == newDate && appointment.StartTime == newTime)
            return ServiceResult.Fail("Please choose a different time.");

        var doctorId = appointment.DoctorProfileId;

        var available = await GetAvailableTimesAsync(doctorId, newDate);
        if (!available.Contains(newTime))
            return ServiceResult.Fail("This time is not available.");

        var step = TimeSpan.FromMinutes(BookingRules.AppointmentMinutes);
        var slots = await _unitOfWork.Slots.FindAsync(s =>
            s.DoctorProfileId == doctorId && s.DayOfWeek == newDate.DayOfWeek);

        var slot = slots.FirstOrDefault(s =>
            newTime >= s.StartTime && newTime.ToTimeSpan() + step <= s.EndTime.ToTimeSpan());

        if (slot is null)
            return ServiceResult.Fail("This time is not available.");

        appointment.AppointmentDate = newDate;
        appointment.StartTime = newTime;
        appointment.AvailabilitySlotId = slot.Id;
        appointment.Status = AppointmentStatus.Pending;
        appointment.ReminderSentAtUtc = null; // new time → a new reminder
        _unitOfWork.Appointments.Update(appointment);

        try
        {
            await _unitOfWork.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            var stillAvailable = await GetAvailableTimesAsync(doctorId, newDate);
            if (!stillAvailable.Contains(newTime))
                return ServiceResult.Fail("This time was just booked by someone else.");

            throw;
        }

        await _notifications.NotifyAsync(appointment.Id, NotificationType.AppointmentRescheduled);
        return ServiceResult.Ok();
    }

    public async Task<IEnumerable<AppointmentDto>> GetPatientAppointmentsAsync(string patientId)
    {
        var appointments = await _unitOfWork.Appointments.FindAsync(a => a.PatientId == patientId);

        var doctorIds = appointments.Select(a => a.DoctorProfileId).Distinct().ToList();
        var doctors = await _unitOfWork.Doctors.FindAsync(d => doctorIds.Contains(d.Id), d => d.User);
        var doctorNames = doctors.ToDictionary(d => d.Id, d => d.User.FullName);

        return appointments
            .OrderBy(a => a.AppointmentDate)
            .ThenBy(a => a.StartTime)
            .Select(a => new AppointmentDto
            {
                Id = a.Id,
                DoctorId = a.DoctorProfileId,
                DoctorName = doctorNames.GetValueOrDefault(a.DoctorProfileId) ?? string.Empty,
                Date = a.AppointmentDate,
                StartTime = a.StartTime,
                Status = a.Status,
                Reason = a.ReasonForVisit,
                Type = a.Type,
                TypeName = AppointmentFactory.Create(a.Type).DisplayName
            });
    }

    private async Task<ServiceResult> RespondAsync(
        int doctorId, int appointmentId, AppointmentStatus newStatus)
    {
        var appointment = await _unitOfWork.Appointments.GetByIdAsync(appointmentId);
        if (appointment is null || appointment.DoctorProfileId != doctorId)
            return ServiceResult.Fail("Appointment not found.");

        if (appointment.Status != AppointmentStatus.Pending)
            return ServiceResult.Fail("Only pending appointments can be confirmed or rejected.");

        if (newStatus == AppointmentStatus.Confirmed && HasPassed(appointment))
            return ServiceResult.Fail("This appointment time has already passed.");

        appointment.Status = newStatus;
        _unitOfWork.Appointments.Update(appointment);
        await _unitOfWork.SaveChangesAsync();

        await _notifications.NotifyAsync(appointment.Id, newStatus == AppointmentStatus.Confirmed
            ? NotificationType.AppointmentConfirmed
            : NotificationType.AppointmentRejected);
        return ServiceResult.Ok();
    }

    private static bool HasPassed(Appointment appointment)
    {
        var now = ClinicClock.Now;
        var today = DateOnly.FromDateTime(now);

        return appointment.AppointmentDate < today
            || (appointment.AppointmentDate == today
                && appointment.StartTime <= TimeOnly.FromDateTime(now));
    }
}
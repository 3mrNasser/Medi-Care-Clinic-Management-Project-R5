using MediCare.Web.Infrastructure;
using MediCare.Services.Common;
using MediCare.Data.Enums;
using MediCare.Services.Interfaces;
using MediCare.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCare.Web.Controllers;

[Authorize(Roles = "Patient")]

public class AppointmentsController : Controller
{
    private readonly IAppointmentService _appointmentService;
    private readonly IDoctorService _doctorService;
    private readonly ICurrentUser _currentUser;
    private readonly IReviewService _reviewService;

    public AppointmentsController(
        IAppointmentService appointmentService,
        IDoctorService doctorService,
        ICurrentUser currentUser,
        IReviewService reviewService)
    {
        _appointmentService = appointmentService;
        _doctorService = doctorService;
        _currentUser = currentUser;
        _reviewService = reviewService;
    }

    [HttpGet]
    public async Task<IActionResult> AvailableTimes(int doctorId, DateOnly date)
    {
        var times = (await _appointmentService.GetAvailableTimesAsync(doctorId, date)).ToList();

        // When the day is full (or already over), point the patient to the next day that has free times.
        DateOnly? next = times.Count == 0
            ? await _appointmentService.GetNextAvailableDateAsync(doctorId, date.AddDays(1))
            : null;

        return Json(new
        {
            times,
            nextDate = next?.ToString("yyyy-MM-dd"),
            nextLabel = next is { } n ? DayLabel(n) : null
        });
    }

    /// <summary>"Monday 30 Nov" in the current language.</summary>
    private static string DayLabel(DateOnly day) => day.ToString("dddd d MMM");

    [HttpGet]
    public async Task<IActionResult> Book(int doctorId, DateOnly? date)
    {
        // Only approved doctors can be booked; show who is being booked (name, specialty, clinic, fee).
        var doctor = await _doctorService.GetByIdAsync(doctorId);
        if (doctor is null || !doctor.IsApproved)
        {
            TempData["Error"] = "This doctor isn't available for booking.";
            return RedirectToAction("Index", "Doctors");
        }

        // No date picked: open on the first day that actually has free times (today's may all be over).
        var selected = date
            ?? await _appointmentService.GetNextAvailableDateAsync(doctorId, ClinicClock.Today)
            ?? ClinicClock.Today;
        ViewBag.Doctor = doctor;
        ViewBag.DoctorId = doctorId;
        ViewBag.Date = selected;
        ViewBag.Reviews = await _reviewService.GetForDoctorAsync(doctorId, take: 5);

        var times = (await _appointmentService.GetAvailableTimesAsync(doctorId, selected)).ToList();
        DateOnly? next = times.Count == 0
            ? await _appointmentService.GetNextAvailableDateAsync(doctorId, selected.AddDays(1))
            : null;
        ViewBag.NextDate = next;
        ViewBag.NextLabel = next is { } n ? DayLabel(n) : null;
        return View(times);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.AppointmentBooked)]
    public async Task<IActionResult> Book(int doctorId, DateOnly date, TimeOnly time, string? reason,
        AppointmentType type = AppointmentType.FirstVisit)
    {
        var result = await _appointmentService.BookAsync(
            _currentUser.UserId!, doctorId, date, time, reason, type);

        if (result.Success)
            TempData["Success"] = "Appointment requested. Waiting for the doctor's confirmation.";
        else
            TempData["Error"] = result.Error;

        return RedirectToAction(nameof(Book), new { doctorId, date = date.ToString("yyyy-MM-dd") });
    }
}
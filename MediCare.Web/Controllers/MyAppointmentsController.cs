using MediCare.Data.Enums;
using MediCare.Web.Infrastructure;
using MediCare.Services.Interfaces;
using MediCare.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
namespace MediCare.Web.Controllers;

[Authorize(Roles = "Patient")]
public class MyAppointmentsController : Controller
{
    private readonly IAppointmentService _appointmentService;
    private readonly IDoctorService _doctorService;
    private readonly ICurrentUser _currentUser;
    private readonly IReviewService _reviewService;

    public MyAppointmentsController(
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

    public async Task<IActionResult> Index()
    {
        var appointments = await _appointmentService.GetPatientAppointmentsAsync(_currentUser.UserId!);
        ViewBag.Ratings = await _reviewService.GetPatientRatingsAsync(_currentUser.UserId!);
        return View(appointments);
    }

    // Rate a completed visit (1-5 stars + optional comment). Once per appointment.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Rate(int appointmentId, int rating, string? comment)
    {
        var result = await _reviewService.AddAsync(_currentUser.UserId!, appointmentId, rating, comment);
        if (result.Success)
            TempData["Success"] = "Thanks! Your rating was saved.";
        else
            TempData["Error"] = result.Error;

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.AppointmentCancelled)]
    public async Task<IActionResult> Cancel(int appointmentId)
    {
        var result = await _appointmentService.CancelAsync(_currentUser.UserId!, appointmentId);
        if (!result.Success)
            TempData["Error"] = result.Error;

        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Reschedule(int appointmentId, DateOnly? date)
    {
        var mine = await _appointmentService.GetPatientAppointmentsAsync(_currentUser.UserId!);
        var appointment = mine.FirstOrDefault(a => a.Id == appointmentId);
        if (appointment is null)
            return NotFound();

        var selected = date ?? appointment.Date;
        var times = await _appointmentService.GetAvailableTimesAsync(appointment.DoctorId, selected);

        ViewBag.AppointmentId = appointmentId;
        ViewBag.Date = selected;
        ViewBag.Current = $"{appointment.Date:yyyy-MM-dd} {appointment.StartTime:HH:mm}";
        ViewBag.Doctor = await _doctorService.GetByIdAsync(appointment.DoctorId);
        return View(times);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.AppointmentRescheduled)]
    public async Task<IActionResult> Reschedule(int appointmentId, DateOnly date, TimeOnly time)
    {
        var result = await _appointmentService.RescheduleAsync(
            _currentUser.UserId!, appointmentId, date, time);

        if (result.Success)
        {
            TempData["Success"] = "Appointment rescheduled. Waiting for the doctor's confirmation.";
            return RedirectToAction(nameof(Index));
        }

        TempData["Error"] = result.Error;
        return RedirectToAction(nameof(Reschedule),
            new { appointmentId, date = date.ToString("yyyy-MM-dd") });
    }
}
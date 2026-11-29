using MediCare.Services.Interfaces;
using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;

namespace MediCare.Web.Controllers;

public class DoctorsController : Controller
{
    private readonly IDoctorService _doctorService;
    private readonly IAppointmentService _appointmentService;
    private readonly ISpecializationService _specializations;

    public DoctorsController(IDoctorService doctorService, IAppointmentService appointmentService, ISpecializationService specializations)
    {
        _doctorService = doctorService;
        _appointmentService = appointmentService;
        _specializations = specializations;
    }

    // Search by specialty, name, location and (optional) a date: only doctors with a free time that day.
    public async Task<IActionResult> Index(string? specialty, string? name, string? location, DateOnly? date)
    {
        var doctors = (await _doctorService.SearchAsync(specialty, name, location)).ToList();

        if (date is { } day)
        {
            var free = new List<MediCare.Services.DTOs.DoctorDto>();
            foreach (var d in doctors)
                if ((await _appointmentService.GetAvailableTimesAsync(d.Id, day)).Any())
                    free.Add(d);
            doctors = free;
        }

        ViewBag.Date = date;
        ViewBag.Specialties = await _specializations.GetActiveNamesAsync();
        return View(doctors);
    }

    // GET /Doctors/Photo/5?v=... — the doctor's profile photo. Approved doctors' photos are public (search, booking);
    // a doctor waiting for approval is only visible to themself and the admin. The URL carries a version, so it can be cached.
    [HttpGet]
    public async Task<IActionResult> Photo(int id)
    {
        var doctor = await _doctorService.GetByIdAsync(id);
        if (doctor is null || !doctor.HasPhoto)
            return NotFound();

        if (!doctor.IsApproved && !User.IsInRole("Admin")
            && (await _doctorService.GetDoctorIdByUserIdAsync(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "")) != id)
            return NotFound();

        var photo = await _doctorService.GetPhotoAsync(id);
        if (photo is null)
            return NotFound();

        Response.Headers.CacheControl = doctor.IsApproved ? "public, max-age=604800" : "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(photo.Value.Content, photo.Value.ContentType);
    }
}

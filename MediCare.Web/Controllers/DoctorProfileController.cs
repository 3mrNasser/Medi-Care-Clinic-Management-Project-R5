using MediCare.Services.Common;
using MediCare.Services.DTOs;
using MediCare.Services.Interfaces;
using MediCare.Web.Security;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCare.Web.Controllers;

// The signed-in doctor edits their profile (specialty, clinic, fee, phone, experience, bio) and photo.
// A new doctor is hidden from patients until the profile is complete and an admin approves it.
[Authorize(Roles = "Doctor")]
public class DoctorProfileController : Controller
{
    private readonly IDoctorService _doctorService;
    private readonly ICurrentUser _currentUser;
    private readonly ISpecializationService _specializations;

    public DoctorProfileController(IDoctorService doctorService, ICurrentUser currentUser, ISpecializationService specializations)
    {
        _doctorService = doctorService;
        _currentUser = currentUser;
        _specializations = specializations;
    }

    [HttpGet]
    public async Task<IActionResult> Index()
    {
        var doctorId = await _currentUser.GetDoctorIdAsync();
        if (doctorId is null)
            return Forbid();

        var doctor = await _doctorService.GetByIdAsync(doctorId.Value);
        if (doctor is null)
            return Forbid();

        // Active specializations (+ the doctor's current one, even if the admin hid it since).
        var names = (await _specializations.GetActiveNamesAsync()).ToList();
        if (!string.IsNullOrWhiteSpace(doctor.Specialty) && !names.Contains(doctor.Specialty))
            names.Insert(0, doctor.Specialty);
        ViewBag.Specialties = names;
        return View(doctor);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(DoctorProfileInput input)
    {
        var specialty = input.Specialty;
        var doctorId = await _currentUser.GetDoctorIdAsync();
        if (doctorId is null)
            return Forbid();

        // Only specializations from the admin's list (or keeping the current one).
        var current = await _doctorService.GetByIdAsync(doctorId.Value);
        var allowed = await _specializations.GetActiveNamesAsync();
        if (!allowed.Contains(specialty ?? "") && specialty != current?.Specialty)
        {
            TempData["Error"] = "Choose a specialty from the list.";
            return RedirectToAction(nameof(Index));
        }

        var result = await _doctorService.UpdateProfileAsync(doctorId.Value, input);
        if (result.Success)
            TempData["Success"] = "Profile saved.";
        else
            TempData["Error"] = result.Error;

        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(5 * 1024 * 1024)]
    public async Task<IActionResult> UploadPhoto(IFormFile? photo)
    {
        var doctorId = await _currentUser.GetDoctorIdAsync();
        if (doctorId is null)
            return Forbid();

        if (photo is null || photo.Length == 0)
            TempData["Error"] = "Choose a photo to upload.";
        else if (photo.Length > DoctorProfileRules.MaxPhotoBytes)
            TempData["Error"] = "The photo must be 2 MB or smaller.";
        else
        {
            using var ms = new MemoryStream();
            await photo.CopyToAsync(ms);
            var result = await _doctorService.SetPhotoAsync(doctorId.Value, ms.ToArray());
            if (result.Success)
                TempData["Success"] = "Photo updated.";
            else
                TempData["Error"] = result.Error;
        }
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemovePhoto()
    {
        var doctorId = await _currentUser.GetDoctorIdAsync();
        if (doctorId is null)
            return Forbid();

        await _doctorService.RemovePhotoAsync(doctorId.Value);
        TempData["Success"] = "Photo removed.";
        return RedirectToAction(nameof(Index));
    }
}

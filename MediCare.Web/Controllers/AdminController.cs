using MediCare.Data.Entities;
using MediCare.Services.Common;
using Microsoft.AspNetCore.Identity;
using MediCare.Data.Enums;
using MediCare.Services.Interfaces;
using MediCare.Web.Infrastructure;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace MediCare.Web.Controllers;

// Admin: analytics dashboard (+ PDF/Excel export), doctors (approval), patients (lock / unlock),
// all appointments (filter / cancel), specializations and the activity log.
[Authorize(Roles = "Admin")]
public class AdminController : Controller
{
    private readonly IDoctorService _doctorService;
    private readonly IAdminService _adminService;
    private readonly IReportService _reportService;
    private readonly ISpecializationService _specializations;
    private readonly UserManager<ApplicationUser> _userManager;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IActivityLogService _activityLog;

    public AdminController(IDoctorService doctorService, IAdminService adminService, IReportService reportService,
        ISpecializationService specializations, UserManager<ApplicationUser> userManager, SignInManager<ApplicationUser> signInManager,
        IActivityLogService activityLog)
    {
        _activityLog = activityLog;
        _userManager = userManager;
        _signInManager = signInManager;
        _doctorService = doctorService;
        _adminService = adminService;
        _reportService = reportService;
        _specializations = specializations;
    }

    // ---------- Dashboard (Chart.js) ----------
    [HttpGet]
    public async Task<IActionResult> Dashboard(DateOnly? from, DateOnly? to)
    {
        var (f, t) = Range(from, to);
        return View(await _reportService.GetAnalyticsAsync(f, t));
    }

    [HttpGet]
    public async Task<IActionResult> ExportExcel(DateOnly? from, DateOnly? to)
    {
        var (f, t) = Range(from, to);
        var bytes = ReportExporter.ToExcel(await _reportService.GetAnalyticsAsync(f, t));
        return File(bytes, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", $"medicare-report-{f:yyyyMMdd}-{t:yyyyMMdd}.xlsx");
    }

    [HttpGet]
    public async Task<IActionResult> ExportPdf(DateOnly? from, DateOnly? to)
    {
        var (f, t) = Range(from, to);
        var bytes = ReportExporter.ToPdf(await _reportService.GetAnalyticsAsync(f, t));
        return File(bytes, "application/pdf", $"medicare-report-{f:yyyyMMdd}-{t:yyyyMMdd}.pdf");
    }

    // Default: the last 12 months (including this one).
    private static (DateOnly From, DateOnly To) Range(DateOnly? from, DateOnly? to)
    {
        var today = ClinicClock.Today;
        var t = to ?? new DateOnly(today.Year, today.Month, 1).AddMonths(1).AddDays(-1);
        var f = from ?? new DateOnly(t.Year, t.Month, 1).AddMonths(-11);
        if (f > t) (f, t) = (t, f);
        if (t.DayNumber - f.DayNumber > 731) f = t.AddYears(-2); // keep reports to 2 years
        return (f, t);
    }

    // ---------- Doctors ----------
    [HttpGet]
    public async Task<IActionResult> Doctors(string? q)
    {
        // Stats use every doctor; the table shows the ones matching the search (name, email, specialty, clinic).
        var all = (await _doctorService.GetAllAsync()).ToList();
        var term = q?.Trim();
        ViewBag.Query = term;
        ViewBag.AllDoctors = all;
        var shown = string.IsNullOrEmpty(term) ? all : all.Where(d =>
            new[] { d.FullName, d.Email, d.Specialty, d.ClinicAddress, d.ClinicPhone ?? "" }
                .Any(f => f.Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();
        return View(shown);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.DoctorApproved)]
    public async Task<IActionResult> Approve(int doctorId, string? q) => await SetApproval(doctorId, true, "Doctor approved. Patients can now find and book them.", q);

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.DoctorBlocked, Flag = "blocked", OffAction = ActivityAction.DoctorUnblocked)]
    public async Task<IActionResult> SetDoctorBlocked(int doctorId, bool blocked, string? q)
    {
        var result = await _adminService.SetDoctorBlockedAsync(doctorId, blocked);
        Flash(result.Success,
            blocked ? "Doctor blocked. They can't sign in, are hidden from patients, and their upcoming appointments were cancelled." : "Doctor unblocked.",
            result.Error);
        return RedirectToAction(nameof(Doctors), new { q });
    }

    private async Task<IActionResult> SetApproval(int doctorId, bool approved, string message, string? q)
    {
        var result = await _doctorService.SetApprovalAsync(doctorId, approved);
        Flash(result.Success, message, result.Error);
        return RedirectToAction(nameof(Doctors), new { q });
    }

    // ---------- Patients ----------
    [HttpGet]
    public async Task<IActionResult> Patients(string? q)
    {
        ViewBag.Query = q;
        return View(await _adminService.GetPatientsAsync(q));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.PatientBlocked, Flag = "locked", OffAction = ActivityAction.PatientUnblocked)]
    public async Task<IActionResult> SetPatientLocked(string patientId, bool locked, string? q)
    {
        var result = await _adminService.SetPatientLockedAsync(patientId, locked);
        Flash(result.Success, locked ? "Account blocked. The patient can't sign in." : "Account unblocked.", result.Error);
        return RedirectToAction(nameof(Patients), new { q });
    }

    // ---------- Appointments ----------
    [HttpGet]
    public async Task<IActionResult> Appointments(AppointmentStatus? status, DateOnly? from, DateOnly? to, string? q)
    {
        ViewBag.Status = status;
        ViewBag.From = from;
        ViewBag.To = to;
        ViewBag.Query = q;
        return View(await _adminService.GetAppointmentsAsync(status, from, to, q));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.AppointmentCancelledByAdmin)]
    public async Task<IActionResult> CancelAppointment(int appointmentId, string? returnUrl)
    {
        var result = await _adminService.CancelAppointmentAsync(appointmentId);
        Flash(result.Success, "Appointment cancelled. The patient and the doctor were notified.", result.Error);
        // Back to the same filtered list (local URLs only).
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)
            ? LocalRedirect(returnUrl)
            : RedirectToAction(nameof(Appointments));
    }

    // ---------- Activity log ----------
    [HttpGet]
    public async Task<IActionResult> Activity(ActivityAction? type, DateOnly? from, DateOnly? to, string? q)
    {
        // Default: the last 7 days (Egypt time).
        var t = to ?? ClinicClock.Today;
        var f = from ?? t.AddDays(-6);
        if (f > t) (f, t) = (t, f);
        ViewBag.Type = type; // not "action": that name is taken by MVC routing
        ViewBag.From = f;
        ViewBag.To = t;
        ViewBag.Query = q;
        return View(await _activityLog.GetAsync(type, f, t, q));
    }

    // ---------- Specializations ----------
    [HttpGet]
    public async Task<IActionResult> Specializations() => View(await _specializations.GetAllAsync(includeHidden: true));

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.SpecializationAdded)]
    public async Task<IActionResult> AddSpecialization(string name, string? description)
    {
        var result = await _specializations.AddAsync(name, description);
        Flash(result.Success, "Specialization added.", result.Error);
        return RedirectToAction(nameof(Specializations));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.SpecializationUpdated)]
    public async Task<IActionResult> UpdateSpecialization(int id, string name, string? description, bool isActive)
    {
        var result = await _specializations.UpdateAsync(id, name, description, isActive);
        Flash(result.Success, "Specialization saved.", result.Error);
        return RedirectToAction(nameof(Specializations));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [LogActivity(ActivityAction.SpecializationDeleted)]
    public async Task<IActionResult> DeleteSpecialization(int id)
    {
        var result = await _specializations.DeleteAsync(id);
        Flash(result.Success, "Specialization deleted.", result.Error);
        return RedirectToAction(nameof(Specializations));
    }

    // ---------- Admin's own profile: name and password ----------
    [HttpGet]
    public async Task<IActionResult> Profile()
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();
        return View(user);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveProfile(string fullName)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        fullName = fullName?.Trim() ?? "";
        if (fullName.Length is 0 or > 100)
        {
            TempData["Error"] = "Enter a name (up to 100 characters).";
            return RedirectToAction(nameof(Profile));
        }

        user.FullName = fullName;
        var result = await _userManager.UpdateAsync(user);
        if (result.Succeeded) await _signInManager.RefreshSignInAsync(user); // the sidebar reads the name from the cookie
        Flash(result.Succeeded, "Profile saved.", "Could not save the profile.");
        return RedirectToAction(nameof(Profile));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword(string currentPassword, string newPassword, string confirmPassword)
    {
        var user = await _userManager.GetUserAsync(User);
        if (user is null) return Challenge();

        string? error = null;
        if (string.IsNullOrEmpty(currentPassword) || string.IsNullOrEmpty(newPassword))
            error = "Fill in all the password fields.";
        else if (newPassword.Length < 6)
            error = "Password must be at least 6 characters.";
        else if (newPassword != confirmPassword)
            error = "Passwords do not match.";
        else
        {
            var result = await _userManager.ChangePasswordAsync(user, currentPassword, newPassword);
            if (result.Succeeded) await _signInManager.RefreshSignInAsync(user);
            else error = result.Errors.Any(e => e.Code == "PasswordMismatch")
                ? "The current password is wrong."
                : "Could not change the password.";
        }

        Flash(error is null, "Your password was changed.", error);
        return RedirectToAction(nameof(Profile));
    }

    private void Flash(bool success, string message, string? error)
    {
        if (success) TempData["Success"] = message;
        else TempData["Error"] = error;
    }
}

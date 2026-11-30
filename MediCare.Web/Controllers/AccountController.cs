using System.Security.Claims;
using MediCare.Data.Entities;
using MediCare.Data.Enums;
using MediCare.Services.DTOs;
using MediCare.Services.Interfaces;
using MediCare.Web.Localization;
using MediCare.Web.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace MediCare.Web.Controllers;

// Sign up, log in / out, access denied, password recovery and Google sign-in.
// Form field names each POST binds are listed in docs/VITALA-FRONTEND.md.
public class AccountController : Controller
{
    private readonly IAuthService _authService;
    private readonly SignInManager<ApplicationUser> _signInManager;
    private readonly IEmailService _emailService;
    private readonly ISpecializationService _specializations;
    private readonly IStringLocalizer<SharedResource> _l;
    private readonly IActivityLogService _activity;

    public AccountController(IAuthService authService, SignInManager<ApplicationUser> signInManager, IEmailService emailService,
        ISpecializationService specializations, IStringLocalizer<SharedResource> l, IActivityLogService activity)
    {
        _activity = activity;
        _l = l;
        _authService = authService;
        _signInManager = signInManager;
        _emailService = emailService;
        _specializations = specializations;
    }

    [HttpGet]
    public IActionResult SelectRole() => View();

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        // Login.cshtml posts returnUrl back as a hidden field (local URLs only), so nothing is kept here.
        // (Keeping it in TempData sent a later, unrelated login to an old page.)
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login(LoginViewModel model, string? returnUrl = null)
    {
        if (!ModelState.IsValid)
            return View(model);

        var result = await _authService.LoginAsync(model.Email, model.Password);
        if (!result.Succeeded || result.User == null)
        {
            await _activity.LogAsync(null, model.Email, null, ActivityAction.SignInFailed, null);
            ModelState.AddModelError(string.Empty, _l.Translate(result.Error ?? "Invalid email or password."));
            return View(model);
        }

        await _signInManager.SignInAsync(result.User, isPersistent: false);
        await _activity.LogAsync(result.User.Id, result.User.FullName, result.Role, ActivityAction.SignedIn, null);

        // Only local URLs are allowed (open redirect protection).
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);

        return RedirectToRoleHome(result.Role);
    }

    // Each role's start page after signing in.
    private IActionResult RedirectToRoleHome(string? role) => role switch
    {
        "Patient" => RedirectToAction("Home", "Patient"),
        "Doctor" => RedirectToAction("Index", "DoctorAppointments"),
        "Admin" => RedirectToAction("Dashboard", "Admin"),
        _ => RedirectToAction("Index", "Home")
    };

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await _signInManager.SignOutAsync();
        return RedirectToAction("Index", "Home");
    }

    [HttpGet]
    public IActionResult AccessDenied() => View();

    [HttpGet]
    public async Task<IActionResult> Signup()
    {
        ViewBag.Specialties = await _specializations.GetActiveNamesAsync();
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(5 * 1024 * 1024)] // the photo is up to 2 MB; the rest of the form is small
    public async Task<IActionResult> Signup(SignupViewModel model)
    {
        ViewBag.Specialties = await _specializations.GetActiveNamesAsync();
        if (ModelState.IsValid)
        {
            var isDoctor = model.Role?.Equals("Doctor", StringComparison.OrdinalIgnoreCase) == true;
            DoctorProfileInput? doctor = null;
            byte[]? photo = null;
            if (isDoctor)
            {
                doctor = new DoctorProfileInput
                {
                    Specialty = model.Specialty ?? "",
                    ClinicAddress = model.ClinicAddress ?? "",
                    ConsultationFee = model.ConsultationFee ?? 0,
                    ClinicPhone = model.ClinicPhone,
                    YearsOfExperience = model.YearsOfExperience,
                    Bio = model.Bio
                };
                if (model.Photo is { Length: > 0 } file)
                {
                    if (file.Length > MediCare.Services.Common.DoctorProfileRules.MaxPhotoBytes)
                    {
                        ModelState.AddModelError("Photo", _l["The photo must be 2 MB or smaller."]);
                        return View(model);
                    }
                    using var ms = new MemoryStream();
                    await file.CopyToAsync(ms);
                    photo = ms.ToArray();
                }
            }

            var result = await _authService.SignupAsync(model.Role, model.FullName, model.Email, model.Password, doctor, photo, isDoctor ? null : model.PhoneNumber,
                isDoctor ? null : model.DateOfBirth, isDoctor ? null : model.Gender);
            if (result.Succeeded)
            {
                await _activity.LogAsync(null, model.FullName, isDoctor ? "Doctor" : "Patient", ActivityAction.SignedUp, model.Email.Trim());
                TempData["Success"] = model.Role?.Equals("Doctor", StringComparison.OrdinalIgnoreCase) == true
                    ? "Account created. You can log in now; patients will find you once an admin approves your profile."
                    : "Account created. Log in to continue.";
                return RedirectToAction(nameof(Login));
            }

            // Field errors (Email, Password) show under their field; the rest at the top.
            foreach (var error in result.Errors)
                ModelState.AddModelError(error.Key, _l.Translate(error.Message));
        }

        return View(model);
    }

    // ---------- Password recovery: ForgotPassword → VerifyOtp → ResetPassword ----------
    // The email (and later the Identity reset token) travel between steps in TempData,
    // which is an encrypted cookie, so the browser can't read or change them.
    private const string ResetEmailKey = "ResetEmail";
    private const string ResetTokenKey = "ResetToken";

    [HttpGet]
    public IActionResult ForgotPassword() => View();

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ForgotPassword(ForgotPasswordViewModel model)
    {
        if (!ModelState.IsValid)
            return View(model);

        await SendResetCodeAsync(model.Email);

        // Same answer whether the email exists or not, so nobody can find out who has an account.
        TempData[ResetEmailKey] = model.Email.Trim();
        TempData.Remove(ResetTokenKey);
        return RedirectToAction(nameof(VerifyOtp));
    }

    [HttpGet]
    public IActionResult VerifyOtp()
    {
        if (TempData.Peek(ResetEmailKey) is not string email)
            return RedirectToAction(nameof(ForgotPassword));
        ViewBag.Email = email;
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> VerifyOtp(VerifyOtpViewModel model)
    {
        if (TempData.Peek(ResetEmailKey) is not string email)
            return RedirectToAction(nameof(ForgotPassword));
        ViewBag.Email = email;

        if (!ModelState.IsValid)
            return View(model);

        var result = await _authService.VerifyPasswordResetCodeAsync(email, model.Code);
        if (!result.Succeeded)
        {
            ModelState.AddModelError(nameof(model.Code), _l.Translate(result.Error));
            return View(model);
        }

        TempData[ResetTokenKey] = result.ResetToken;
        return RedirectToAction(nameof(ResetPassword));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResendOtp()
    {
        if (TempData.Peek(ResetEmailKey) is not string email)
            return RedirectToAction(nameof(ForgotPassword));

        await SendResetCodeAsync(email);
        TempData["Success"] = "If the email has an account, a new code is on its way.";
        return RedirectToAction(nameof(VerifyOtp));
    }

    [HttpGet]
    public IActionResult ResetPassword()
    {
        if (TempData.Peek(ResetEmailKey) is null || TempData.Peek(ResetTokenKey) is null)
            return RedirectToAction(nameof(ForgotPassword));
        return View();
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ResetPassword(ResetPasswordViewModel model)
    {
        if (TempData.Peek(ResetEmailKey) is not string email || TempData.Peek(ResetTokenKey) is not string token)
            return RedirectToAction(nameof(ForgotPassword));

        if (!ModelState.IsValid)
            return View(model);

        var result = await _authService.ResetPasswordAsync(email, token, model.NewPassword);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors)
                ModelState.AddModelError(error.Key, _l.Translate(error.Message));
            return View(model);
        }

        TempData.Remove(ResetEmailKey);
        TempData.Remove(ResetTokenKey);
        await _activity.LogAsync(null, email, null, ActivityAction.PasswordReset, null);
        TempData["Success"] = "Your password was changed. Log in with the new password.";
        return RedirectToAction(nameof(Login));
    }

    private async Task SendResetCodeAsync(string email)
    {
        var code = await _authService.CreatePasswordResetCodeAsync(email);
        if (code == null)
            return; // no account, or a code was sent less than a minute ago

        var body = $"""
            <p>Your Vitala verification code is:</p>
            <p style="font-size:28px;font-weight:700;letter-spacing:6px">{code}</p>
            <p>It expires in 10 minutes. If you didn't ask to reset your password, ignore this email.</p>
            """;
        await _emailService.SendAsync(email.Trim(), "Your Vitala verification code", body);
    }

    // ---------- Google sign-in ----------
    // Works when Authentication:Google:ClientId and ClientSecret are set (user-secrets); otherwise the button is hidden.
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ExternalLogin(string provider, string? returnUrl = null)
    {
        var schemes = await _signInManager.GetExternalAuthenticationSchemesAsync();
        if (!schemes.Any(s => s.Name == provider))
        {
            TempData["Error"] = "Google sign-in isn't set up yet.";
            return RedirectToAction(nameof(Login));
        }

        var redirectUrl = Url.Action(nameof(ExternalLoginCallback), new { returnUrl });
        var properties = _signInManager.ConfigureExternalAuthenticationProperties(provider, redirectUrl);
        return Challenge(properties, provider);
    }

    [HttpGet]
    public async Task<IActionResult> ExternalLoginCallback(string? returnUrl = null, string? remoteError = null)
    {
        if (remoteError != null)
        {
            TempData["Error"] = "Google sign-in was cancelled or failed.";
            return RedirectToAction(nameof(Login));
        }

        var info = await _signInManager.GetExternalLoginInfoAsync();
        var email = info?.Principal.FindFirstValue(ClaimTypes.Email);
        // Google sends email_verified; only trust verified addresses (they may match an existing account).
        var verified = info?.Principal.FindFirstValue("email_verified");
        if (info == null || string.IsNullOrEmpty(email) || string.Equals(verified, "false", StringComparison.OrdinalIgnoreCase))
        {
            TempData["Error"] = "Google didn't share a verified email address.";
            return RedirectToAction(nameof(Login));
        }

        var result = await _authService.FindOrCreateExternalUserAsync(email, info.Principal.FindFirstValue(ClaimTypes.Name));
        if (!result.Succeeded || result.User == null)
        {
            TempData["Error"] = "Could not sign in with Google.";
            return RedirectToAction(nameof(Login));
        }

        // Remember the Google login on the account (first time only).
        var logins = await _signInManager.UserManager.GetLoginsAsync(result.User);
        if (!logins.Any(l => l.LoginProvider == info.LoginProvider && l.ProviderKey == info.ProviderKey))
            await _signInManager.UserManager.AddLoginAsync(result.User, info);

        await _signInManager.SignInAsync(result.User, isPersistent: false);
        await _activity.LogAsync(result.User.Id, result.User.FullName, result.Role, ActivityAction.SignedIn, "Google");

        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
            return Redirect(returnUrl);
        return RedirectToRoleHome(result.Role);
    }
}
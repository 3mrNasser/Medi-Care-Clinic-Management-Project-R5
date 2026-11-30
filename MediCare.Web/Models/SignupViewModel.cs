using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Http;

namespace MediCare.Web.Models;

public class SignupViewModel
{
    // Nullable on purpose: the service rejects bad or missing roles with a message the form can show.
    public string? Role { get; set; }

    [Required(ErrorMessage = "Full name is required.")]
    [StringLength(100, ErrorMessage = "Full name must be 100 characters or fewer.")]
    public string FullName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Email is required.")]
    [EmailAddress(ErrorMessage = "Enter a valid email address.")]
    public string Email { get; set; } = string.Empty;

    [Required(ErrorMessage = "Password is required.")]
    [MinLength(6, ErrorMessage = "Password must be at least 6 characters.")]
    public string Password { get; set; } = string.Empty;

    [Required(ErrorMessage = "Please confirm your password.")]
    [Compare(nameof(Password), ErrorMessage = "Passwords do not match.")]
    public string ConfirmPassword { get; set; } = string.Empty;

    // Required for patients (checked in AuthService, so the doctor form doesn't need it).
    public string? PhoneNumber { get; set; }
    public DateOnly? DateOfBirth { get; set; }
    public string? Gender { get; set; }

    // Doctor sign-up only (checked in AuthService, so a patient form doesn't need them).
    public string? Specialty { get; set; }
    public string? ClinicAddress { get; set; }
    public decimal? ConsultationFee { get; set; }
    public string? ClinicPhone { get; set; }
    public int? YearsOfExperience { get; set; }
    public string? Bio { get; set; }
    public IFormFile? Photo { get; set; }
}
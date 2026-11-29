using MediCare.Data.Enums;

namespace MediCare.Data.Entities;

/// <summary>
/// One line in the admin's activity log: who did what, to what, and when.
/// The user's id and name are copied (no foreign key), so the log stays readable after an account changes.
/// </summary>
public class ActivityLog
{
    public long Id { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;

    /// <summary>Who did it; null when nobody was signed in (e.g. a failed sign-in).</summary>
    public string? UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    /// <summary>Admin, Doctor or Patient (empty when unknown).</summary>
    public string Role { get; set; } = string.Empty;

    public ActivityAction Action { get; set; }

    /// <summary>What it was done to, e.g. "Mona Ali → Dr. Sara · 2026-12-03 10:00" or a doctor's name.</summary>
    public string? Subject { get; set; }
}

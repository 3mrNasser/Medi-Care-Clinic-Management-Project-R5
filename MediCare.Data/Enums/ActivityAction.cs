namespace MediCare.Data.Enums;

/// <summary>What happened, for the admin's activity log. Stored as text, so new values can be added at the end or anywhere.</summary>
public enum ActivityAction
{
    // Accounts
    SignedIn,
    SignInFailed,
    SignedUp,
    PasswordReset,

    // Appointments
    AppointmentBooked,
    AppointmentCancelled,
    AppointmentRescheduled,
    AppointmentConfirmed,
    AppointmentRejected,
    AppointmentCompleted,
    AppointmentNoShow,
    AppointmentCancelledByAdmin,

    // Admin
    DoctorApproved,
    DoctorBlocked,
    DoctorUnblocked,
    PatientBlocked,
    PatientUnblocked,
    SpecializationAdded,
    SpecializationUpdated,
    SpecializationDeleted
}

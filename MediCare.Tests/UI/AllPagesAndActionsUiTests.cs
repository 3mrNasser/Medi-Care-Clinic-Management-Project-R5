using System.Net;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using MediCare.Data.Context;
using MediCare.Data.Enums;
using MediCare.Data.Seed;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace MediCare.Tests.UI;

/// <summary>
/// Smoke tests for the whole site: every page each role can reach (by crawling the links it is shown)
/// opens without a server error, and every form that writes data really saves it to the database.
/// </summary>
public sealed partial class AllPagesAndActionsUiTests : IClassFixture<MediCareWebFactory>
{
    private const string PatientEmail = "patient.test@medicare.test";
    private const string DoctorEmail = "ahmed.hassan@medicare.test";

    private readonly MediCareWebFactory _factory;

    public AllPagesAndActionsUiTests(MediCareWebFactory factory) => _factory = factory;

    private HttpClient NewBrowser() =>
        _factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    [GeneratedRegex("name=\"__RequestVerificationToken\"[^>]*value=\"([^\"]+)\"")]
    private static partial Regex TokenRegex();

    [GeneratedRegex("name=\"time\" value=\"(\\d{2}:\\d{2})\"")]
    private static partial Regex TimeRegex();

    [GeneratedRegex("href=\"(/[^\"#?]*)(\\?[^\"#]*)?\"")]
    private static partial Regex LinkRegex();

    private static async Task<string> TokenFromAsync(HttpClient browser, string url)
    {
        var html = await browser.GetStringAsync(url);
        var match = TokenRegex().Match(html);
        Assert.True(match.Success, $"No antiforgery token on {url}");
        return WebUtility.HtmlDecode(match.Groups[1].Value);
    }

    private static Task<HttpResponseMessage> PostFormAsync(HttpClient browser, string url, string token,
        params (string Key, string Value)[] fields) =>
        browser.PostAsync(url, new FormUrlEncodedContent(fields
            .Select(f => new KeyValuePair<string, string>(f.Key, f.Value))
            .Append(new("__RequestVerificationToken", token))));

    private static async Task<HttpClient> LoggedInAsync(HttpClient browser, string email)
    {
        var token = await TokenFromAsync(browser, "/Account/Login");
        var login = await PostFormAsync(browser, "/Account/Login", token,
            ("Email", email), ("Password", IdentitySeeder.DevPassword));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        return browser;
    }

    private T WithDb<T>(Func<ApplicationDbContext, T> query)
    {
        using var scope = _factory.Services.CreateScope();
        return query(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
    }

    private static void AssertSaved(HttpResponseMessage response, string what)
    {
        Assert.True(response.StatusCode is HttpStatusCode.Redirect or HttpStatusCode.OK,
            $"{what}: unexpected {(int)response.StatusCode}");
    }

    /// <summary>Books the first free time with Dr. Ahmed Hassan and returns the new appointment id.</summary>
    private async Task<int> BookAsync(HttpClient patient)
    {
        var url = $"/Appointments/Book?doctorId={_factory.DoctorId}&date={_factory.BookableDay:yyyy-MM-dd}";
        var html = await patient.GetStringAsync(url);
        var time = TimeRegex().Match(html);
        Assert.True(time.Success, "The booking page shows no free times.");
        var token = WebUtility.HtmlDecode(TokenRegex().Match(html).Groups[1].Value);

        var response = await PostFormAsync(patient, "/Appointments/Book", token,
            ("doctorId", _factory.DoctorId.ToString()),
            ("date", _factory.BookableDay.ToString("yyyy-MM-dd")),
            ("time", time.Groups[1].Value),
            ("type", nameof(AppointmentType.FirstVisit)),
            ("reason", "Smoke test visit"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);

        var start = TimeOnly.Parse(time.Groups[1].Value);
        return WithDb(db => db.Appointments.AsNoTracking().Single(a => a.DoctorProfileId == _factory.DoctorId
            && a.AppointmentDate == _factory.BookableDay && a.StartTime == start
            && a.Status == AppointmentStatus.Pending).Id);
    }

    /// <summary>Visits can only be completed / marked no-show after their time, so move one into the past.</summary>
    private void MoveToYesterday(int appointmentId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var appointment = db.Appointments.Single(a => a.Id == appointmentId);
        appointment.AppointmentDate = DateOnly.FromDateTime(DateTime.Now.AddDays(-1));
        db.SaveChanges();
    }

    // ---------- every page opens ----------

    [Theory]
    [InlineData(null, "/")]
    [InlineData(PatientEmail, "/Patient/Home")]
    [InlineData(DoctorEmail, "/DoctorAppointments")]
    [InlineData(IdentitySeeder.AdminEmail, "/Admin/Dashboard")]
    public async Task Every_linked_page_opens_without_a_server_error(string? email, string start)
    {
        var browser = NewBrowser();
        if (email != null) await LoggedInAsync(browser, email);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<string>(new[] { start });
        var failures = new List<string>();

        while (queue.Count > 0 && seen.Count < 80)
        {
            var url = queue.Dequeue();
            if (!seen.Add(url)) continue;

            var response = await browser.GetAsync(url);
            var code = (int)response.StatusCode;
            if (code >= 500 || response.StatusCode == HttpStatusCode.NotFound)
            {
                failures.Add($"{url} -> {code}");
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK
                || response.Content.Headers.ContentType?.MediaType != "text/html")
                continue;

            var html = await response.Content.ReadAsStringAsync();
            foreach (Match link in LinkRegex().Matches(html))
            {
                var path = link.Groups[1].Value;
                var target = path + WebUtility.HtmlDecode(link.Groups[2].Value);
                if (path.StartsWith("/lib/") || path.StartsWith("/css/") || path.StartsWith("/js/")
                    || path.StartsWith("/images/") || path.StartsWith("//") || path.Contains('.')
                    || path.Contains("Logout", StringComparison.OrdinalIgnoreCase)
                    || path.Contains("Export", StringComparison.OrdinalIgnoreCase))
                    continue;
                queue.Enqueue(target);
            }
        }

        Assert.True(failures.Count == 0, "Broken pages:\n" + string.Join("\n", failures));
        Assert.True(seen.Count > 1, "The crawl found no links.");
    }

    [Theory]
    [InlineData(PatientEmail, new[] { "/MyAppointments", "/MyPrescriptions", "/MyMedicalRecords", "/Doctors", "/Notifications", "/PatientProfile", "/Documents" })]
    [InlineData(DoctorEmail, new[] { "/DoctorAppointments", "/Availability", "/DoctorProfile", "/Notifications", "/DoctorAppointments/Events" })]
    [InlineData(IdentitySeeder.AdminEmail, new[] { "/Admin/Dashboard", "/Admin/Doctors", "/Admin/Patients", "/Admin/Appointments", "/Admin/Specializations", "/Admin/Profile", "/Admin/ExportExcel", "/Admin/ExportPdf" })]
    public async Task Main_pages_of_each_role_open(string email, string[] pages)
    {
        var browser = await LoggedInAsync(NewBrowser(), email);
        foreach (var page in pages)
        {
            var response = await browser.GetAsync(page);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{page} -> {(int)response.StatusCode}");
        }
    }

    // ---------- every form saves ----------

    [Fact]
    public async Task Patient_reschedules_then_cancels()
    {
        var patient = await LoggedInAsync(NewBrowser(), PatientEmail);
        var id = await BookAsync(patient);

        var html = await patient.GetStringAsync($"/MyAppointments/Reschedule?appointmentId={id}&date={_factory.BookableDay:yyyy-MM-dd}");
        var token = WebUtility.HtmlDecode(TokenRegex().Match(html).Groups[1].Value);
        var newTime = TimeRegex().Matches(html).Select(m => m.Groups[1].Value)
            .First(t => TimeOnly.Parse(t) != WithDb(db => db.Appointments.AsNoTracking().Single(a => a.Id == id).StartTime));
        AssertSaved(await PostFormAsync(patient, "/MyAppointments/Reschedule", token,
            ("appointmentId", id.ToString()), ("date", _factory.BookableDay.ToString("yyyy-MM-dd")), ("time", newTime)), "Reschedule");
        Assert.Equal(TimeOnly.Parse(newTime), WithDb(db => db.Appointments.AsNoTracking().Single(a => a.Id == id).StartTime));

        token = await TokenFromAsync(patient, "/MyAppointments");
        AssertSaved(await PostFormAsync(patient, "/MyAppointments/Cancel", token, ("appointmentId", id.ToString())), "Cancel");
        Assert.Equal(AppointmentStatus.Cancelled, WithDb(db => db.Appointments.AsNoTracking().Single(a => a.Id == id).Status));
    }

    [Fact]
    public async Task Doctor_completes_visit_with_record_and_prescription_and_patient_sees_them()
    {
        var patient = await LoggedInAsync(NewBrowser(), PatientEmail);
        var id = await BookAsync(patient);

        var doctor = await LoggedInAsync(NewBrowser(), DoctorEmail);
        var token = await TokenFromAsync(doctor, "/DoctorAppointments");
        AssertSaved(await PostFormAsync(doctor, "/DoctorAppointments/Confirm", token, ("appointmentId", id.ToString())), "Confirm");

        // The visit happens, then the doctor completes it and writes the record and prescription.
        MoveToYesterday(id);
        AssertSaved(await PostFormAsync(doctor, "/DoctorAppointments/Complete", token, ("appointmentId", id.ToString())), "Complete");

        token = await TokenFromAsync(doctor, $"/MedicalRecords/Edit?appointmentId={id}");
        AssertSaved(await PostFormAsync(doctor, "/MedicalRecords/Save", token,
            ("appointmentId", id.ToString()), ("diagnosis", "Smoke diagnosis"), ("notes", "Rest")), "Medical record");

        token = await TokenFromAsync(doctor, $"/Prescriptions?appointmentId={id}");
        AssertSaved(await PostFormAsync(doctor, "/Prescriptions/Add", token,
            ("appointmentId", id.ToString()), ("medicationName", "SmokeMed"), ("dosage", "500mg"),
            ("frequency", "Twice a day"), ("durationDays", "5")), "Prescription");

        Assert.Equal(AppointmentStatus.Completed, WithDb(db => db.Appointments.AsNoTracking().Single(a => a.Id == id).Status));
        Assert.True(WithDb(db => db.MedicalRecords.Any(r => r.AppointmentId == id && r.Diagnosis == "Smoke diagnosis")));
        Assert.True(WithDb(db => db.Prescriptions.Any(p => p.MedicationName == "SmokeMed")));
        Assert.Contains("SmokeMed", await patient.GetStringAsync("/MyPrescriptions"));
        Assert.Contains("Smoke diagnosis", await patient.GetStringAsync("/MyMedicalRecords"));
    }

    [Fact]
    public async Task Doctor_rejects_and_marks_no_show()
    {
        var patient = await LoggedInAsync(NewBrowser(), PatientEmail);
        var rejected = await BookAsync(patient);
        var noShow = await BookAsync(patient);

        var doctor = await LoggedInAsync(NewBrowser(), DoctorEmail);
        var token = await TokenFromAsync(doctor, "/DoctorAppointments");
        AssertSaved(await PostFormAsync(doctor, "/DoctorAppointments/Reject", token, ("appointmentId", rejected.ToString())), "Reject");
        AssertSaved(await PostFormAsync(doctor, "/DoctorAppointments/Confirm", token, ("appointmentId", noShow.ToString())), "Confirm");
        MoveToYesterday(noShow);
        AssertSaved(await PostFormAsync(doctor, "/DoctorAppointments/NoShow", token, ("appointmentId", noShow.ToString())), "No-show");

        Assert.Equal(AppointmentStatus.Rejected, WithDb(db => db.Appointments.AsNoTracking().Single(a => a.Id == rejected).Status));
        Assert.Equal(AppointmentStatus.NoShow, WithDb(db => db.Appointments.AsNoTracking().Single(a => a.Id == noShow).Status));
    }

    [Fact]
    public async Task Doctor_edits_profile_hours_and_days_off()
    {
        var doctor = await LoggedInAsync(NewBrowser(), DoctorEmail);
        var token = await TokenFromAsync(doctor, "/DoctorProfile");
        AssertSaved(await PostFormAsync(doctor, "/DoctorProfile/Save", token,
            ("specialty", "Cardiology"), ("clinicAddress", "Smoke Street 1"), ("consultationFee", "450")), "Profile");
        Assert.True(WithDb(db => db.DoctorProfiles.Any(d => d.Id == _factory.DoctorId && d.ClinicAddress == "Smoke Street 1")));

        token = await TokenFromAsync(doctor, "/Availability");
        var day = _factory.BookableDay.AddDays(1).DayOfWeek;
        AssertSaved(await PostFormAsync(doctor, "/Availability/Add", token,
            ("day", day.ToString()), ("start", "18:00"), ("end", "20:00")), "Add hours");
        var slotId = WithDb(db => db.AvailabilitySlots.AsNoTracking()
            .Single(s => s.DoctorProfileId == _factory.DoctorId && s.DayOfWeek == day && s.StartTime == new TimeOnly(18, 0)).Id);
        AssertSaved(await PostFormAsync(doctor, "/Availability/Remove", token, ("slotId", slotId.ToString())), "Remove hours");
        Assert.False(WithDb(db => db.AvailabilitySlots.Any(s => s.Id == slotId)));

        var offDay = _factory.BookableDay.AddDays(14);
        AssertSaved(await PostFormAsync(doctor, "/Availability/AddTimeOff", token,
            ("date", offDay.ToString("yyyy-MM-dd")), ("reason", "Conference")), "Day off");
        Assert.True(WithDb(db => db.DoctorTimeOffs.Any(t => t.DoctorProfileId == _factory.DoctorId && t.Date == offDay)));
    }

    [Fact]
    public async Task Patient_saves_profile_and_uploads_a_document()
    {
        var patient = await LoggedInAsync(NewBrowser(), PatientEmail);
        var token = await TokenFromAsync(patient, "/PatientProfile");
        AssertSaved(await PostFormAsync(patient, "/PatientProfile/Save", token,
            ("FullName", "Test Patient"), ("PhoneNumber", "+201000000000"), ("Gender", "Male"), ("DateOfBirth", "1990-01-15"), ("BloodType", "O+"),
            ("Allergies", "Penicillin")), "Patient profile");
        Assert.True(WithDb(db => db.PatientProfiles.Any(p => p.Allergies == "Penicillin")));

        token = await TokenFromAsync(patient, "/Documents");
        var pdf = new ByteArrayContent("%PDF-1.4 smoke test"u8.ToArray());
        pdf.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var form = new MultipartFormDataContent
        {
            { new StringContent(token), "__RequestVerificationToken" },
            { new StringContent("Smoke blood test"), "title" },
            { new StringContent("Test result"), "category" },
            { pdf, "file", "blood.pdf" }
        };
        AssertSaved(await patient.PostAsync("/Documents/Upload", form), "Upload");
        var docId = WithDb(db => db.MedicalDocuments.AsNoTracking().Single(d => d.Title == "Smoke blood test").Id);

        var download = await patient.GetAsync($"/Documents/Download?id={docId}");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Notifications_can_be_marked_read()
    {
        var patient = await LoggedInAsync(NewBrowser(), PatientEmail);
        var id = await BookAsync(patient);
        var doctor = await LoggedInAsync(NewBrowser(), DoctorEmail);
        var token = await TokenFromAsync(doctor, "/DoctorAppointments");
        await PostFormAsync(doctor, "/DoctorAppointments/Confirm", token, ("appointmentId", id.ToString()));

        token = await TokenFromAsync(patient, "/Notifications");
        AssertSaved(await PostFormAsync(patient, "/Notifications/MarkAllRead", token), "Mark all read");
        var unread = await patient.GetStringAsync("/Notifications/UnreadCount");
        Assert.Contains("0", unread);
    }

    [Fact]
    public async Task Admin_manages_doctors_specializations_patients_and_appointments()
    {
        var admin = await LoggedInAsync(NewBrowser(), IdentitySeeder.AdminEmail);

        var pendingDoctor = WithDb(db => db.DoctorProfiles.AsNoTracking().First(d => !d.IsApproved).Id);

        // Search on the doctors page filters the table.
        var found = await admin.GetStringAsync("/Admin/Doctors?q=Ahmed");
        Assert.Contains("Dr. Ahmed Hassan", found);
        Assert.Contains("No doctors found", await admin.GetStringAsync("/Admin/Doctors?q=zzz-nobody"));

        var token = await TokenFromAsync(admin, "/Admin/Doctors");
        AssertSaved(await PostFormAsync(admin, "/Admin/Approve", token, ("doctorId", pendingDoctor.ToString())), "Approve");
        Assert.True(WithDb(db => db.DoctorProfiles.Single(d => d.Id == pendingDoctor).IsApproved));
        AssertSaved(await PostFormAsync(admin, "/Admin/SetDoctorBlocked", token, ("doctorId", pendingDoctor.ToString()), ("blocked", "true")), "Block doctor");
        Assert.False(WithDb(db => db.DoctorProfiles.Single(d => d.Id == pendingDoctor).IsApproved));
        Assert.True(WithDb(db => db.Users.Single(u => u.Id == db.DoctorProfiles.Single(d => d.Id == pendingDoctor).UserId).LockoutEnd > DateTimeOffset.UtcNow));
        AssertSaved(await PostFormAsync(admin, "/Admin/SetDoctorBlocked", token, ("doctorId", pendingDoctor.ToString()), ("blocked", "false")), "Unblock doctor");
        Assert.True(WithDb(db => db.DoctorProfiles.Single(d => d.Id == pendingDoctor).IsApproved));
        Assert.Null(WithDb(db => db.Users.Single(u => u.Id == db.DoctorProfiles.Single(d => d.Id == pendingDoctor).UserId).LockoutEnd));

        token = await TokenFromAsync(admin, "/Admin/Specializations");
        AssertSaved(await PostFormAsync(admin, "/Admin/AddSpecialization", token,
            ("name", "Smoke Medicine"), ("description", "Test")), "Add specialization");
        var specId = WithDb(db => db.Specializations.AsNoTracking().Single(s => s.Name == "Smoke Medicine").Id);
        AssertSaved(await PostFormAsync(admin, "/Admin/UpdateSpecialization", token,
            ("id", specId.ToString()), ("name", "Smoke Medicine 2"), ("description", "Test"), ("isActive", "false")), "Update specialization");
        Assert.True(WithDb(db => db.Specializations.Any(s => s.Id == specId && s.Name == "Smoke Medicine 2" && !s.IsActive)));

        var patientId = WithDb(db => db.Users.AsNoTracking().Single(u => u.Email == PatientEmail).Id);
        token = await TokenFromAsync(admin, "/Admin/Patients");
        AssertSaved(await PostFormAsync(admin, "/Admin/SetPatientLocked", token, ("patientId", patientId), ("locked", "true")), "Lock");
        Assert.True(WithDb(db => db.Users.Single(u => u.Id == patientId).LockoutEnd > DateTimeOffset.UtcNow));
        AssertSaved(await PostFormAsync(admin, "/Admin/SetPatientLocked", token, ("patientId", patientId), ("locked", "false")), "Unlock");
        Assert.False(WithDb(db => db.Users.Single(u => u.Id == patientId).LockoutEnd > DateTimeOffset.UtcNow));

        var patient = await LoggedInAsync(NewBrowser(), PatientEmail);
        var id = await BookAsync(patient);
        token = await TokenFromAsync(admin, "/Admin/Appointments");
        AssertSaved(await PostFormAsync(admin, "/Admin/CancelAppointment", token, ("appointmentId", id.ToString())), "Admin cancel");
        Assert.Equal(AppointmentStatus.Cancelled, WithDb(db => db.Appointments.AsNoTracking().Single(a => a.Id == id).Status));

        // Blocking a doctor cancels their upcoming visits and tells the patient; unblocking makes them bookable again.
        var upcoming = await BookAsync(patient);
        token = await TokenFromAsync(admin, "/Admin/Doctors");
        AssertSaved(await PostFormAsync(admin, "/Admin/SetDoctorBlocked", token, ("doctorId", _factory.DoctorId.ToString()), ("blocked", "true")), "Block booked doctor");
        Assert.Equal(AppointmentStatus.Cancelled, WithDb(db => db.Appointments.AsNoTracking().Single(a => a.Id == upcoming).Status));
        Assert.True(WithDb(db => db.Notifications.Any(n => n.AppointmentId == upcoming && n.UserId == patientId
            && n.Type == NotificationType.AppointmentCancelledByClinic)));
        AssertSaved(await PostFormAsync(admin, "/Admin/SetDoctorBlocked", token, ("doctorId", _factory.DoctorId.ToString()), ("blocked", "false")), "Unblock booked doctor");
        Assert.True(WithDb(db => db.DoctorProfiles.Single(d => d.Id == _factory.DoctorId).IsApproved));

        // Everything above is in the activity log, with who did it and to what.
        var log = await admin.GetStringAsync("/Admin/Activity");
        Assert.Contains("Signed in", log);
        Assert.Contains("Booked an appointment", log);
        Assert.Contains("Blocked a doctor", log);
        Assert.Contains("Unblocked a doctor", log);
        Assert.Contains("Added a specialization", log);
        Assert.Contains("Dr. Ahmed Hassan", log);
        Assert.True(WithDb(db => db.ActivityLogs.Any(l => l.Action == ActivityAction.DoctorBlocked
            && l.Role == "Admin" && l.Subject == "Dr. Ahmed Hassan")));
        Assert.Contains("Blocked a doctor", await admin.GetStringAsync("/Admin/Activity?type=DoctorBlocked"));
        Assert.DoesNotContain("vt-badge--completed\">Signed in</span>", await admin.GetStringAsync("/Admin/Activity?type=DoctorBlocked"));
        Assert.Contains("vt-badge--completed\">Signed in</span>", log);
        // Search narrows the log; the admin filter forms apply on change and filter rows while typing.
        Assert.Contains("\">Blocked a doctor</span>", await admin.GetStringAsync("/Admin/Activity?q=Ahmed"));
        Assert.DoesNotContain("\">Blocked a doctor</span>", await admin.GetStringAsync("/Admin/Activity?q=no-such-text-xyz"));
        foreach (var page in new[] { "Activity", "Appointments", "Doctors", "Patients" })
        {
            var html = await admin.GetStringAsync($"/Admin/{page}");
            Assert.Contains("class=\"vt-toolbar\" data-vt-autosubmit", html);
            Assert.Contains("data-vt-row-filter", html);
        }
    }

    [Fact]
    public async Task New_patient_can_sign_up_and_book()
    {
        var browser = NewBrowser();
        var token = await TokenFromAsync(browser, "/Account/Signup?role=Patient");
        // No mobile number: the form comes back with an error and no account is made.
        var noPhone = await PostFormAsync(browser, "/Account/Signup", token,
            ("FullName", "Smoke No Phone"), ("Email", "no.phone@medicare.test"),
            ("Password", "Smoke12345"), ("ConfirmPassword", "Smoke12345"), ("Role", "Patient"));
        Assert.Equal(HttpStatusCode.OK, noPhone.StatusCode);
        Assert.False(WithDb(db => db.Users.Any(u => u.Email == "no.phone@medicare.test")));

        // No gender / date of birth: also rejected.
        var noGender = await PostFormAsync(browser, "/Account/Signup", token,
            ("FullName", "Smoke No Gender"), ("Email", "no.gender@medicare.test"), ("PhoneNumber", "01001234567"),
            ("Password", "Smoke12345"), ("ConfirmPassword", "Smoke12345"), ("Role", "Patient"));
        Assert.Equal(HttpStatusCode.OK, noGender.StatusCode);
        Assert.False(WithDb(db => db.Users.Any(u => u.Email == "no.gender@medicare.test")));

        var signup = await PostFormAsync(browser, "/Account/Signup", token,
            ("FullName", "Smoke New Patient"), ("Email", "new.patient@medicare.test"), ("PhoneNumber", "01001234567"),
            ("Gender", "Female"), ("DateOfBirth", "1998-03-10"),
            ("Password", "Smoke12345"), ("ConfirmPassword", "Smoke12345"), ("Role", "Patient"));
        Assert.Equal(HttpStatusCode.Redirect, signup.StatusCode);
        var newUser = WithDb(db => db.Users.Single(u => u.Email == "new.patient@medicare.test"));
        Assert.Equal("01001234567", newUser.PhoneNumber);
        Assert.True(WithDb(db => db.PatientProfiles.Any(p => p.UserId == newUser.Id && p.Gender == "Female" && p.DateOfBirth == new DateOnly(1998, 3, 10))));
    }

    // ---------- doctor sign-up with full profile + photo, ratings ----------

    // A real 1x1 PNG.
    private static readonly byte[] TinyPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==");

    private static Task<HttpResponseMessage> PostMultipartAsync(HttpClient browser, string url, string token,
        (string Name, byte[] Bytes, string FileName)? file, params (string Key, string Value)[] fields)
    {
        var content = new MultipartFormDataContent();
        foreach (var (key, value) in fields)
            content.Add(new StringContent(value), key);
        content.Add(new StringContent(token), "__RequestVerificationToken");
        if (file is { } f)
        {
            var bytes = new ByteArrayContent(f.Bytes);
            bytes.Headers.ContentType = new MediaTypeHeaderValue("image/png");
            content.Add(bytes, f.Name, f.FileName);
        }
        return browser.PostAsync(url, content);
    }

    [Fact]
    public async Task Doctor_signs_up_with_full_profile_and_photo_and_appears_after_approval()
    {
        const string email = "new.doctor@medicare.test";
        var browser = NewBrowser();
        var token = await TokenFromAsync(browser, "/Account/Signup?role=Doctor");
        var signup = await PostMultipartAsync(browser, "/Account/Signup", token, ("Photo", TinyPng, "me.png"),
            ("Role", "Doctor"), ("FullName", "Dr. Smoke Signup"), ("Email", email),
            ("Password", IdentitySeeder.DevPassword), ("ConfirmPassword", IdentitySeeder.DevPassword),
            ("Specialty", "Cardiology"), ("ClinicAddress", "1 Smoke St, Tanta"), ("ConsultationFee", "275"),
            ("ClinicPhone", "0100 000 0000"), ("YearsOfExperience", "9"), ("Bio", "Heart specialist."));
        Assert.Equal(HttpStatusCode.Redirect, signup.StatusCode);

        var profile = WithDb(db => db.DoctorProfiles.AsNoTracking().Single(d => d.User.Email == email));
        Assert.False(profile.IsApproved);
        Assert.Equal("Cardiology", profile.Specialty);
        Assert.Equal(275m, profile.ConsultationFee);
        Assert.Equal(9, profile.YearsOfExperience);
        Assert.Equal("Heart specialist.", profile.Bio);
        Assert.NotNull(profile.PhotoUpdatedAtUtc);
        Assert.True(WithDb(db => db.DoctorPhotos.Any(p => p.DoctorProfileId == profile.Id && p.ContentType == "image/png")));

        // Not approved yet: hidden from search and the photo isn't public.
        Assert.DoesNotContain("Dr. Smoke Signup", await NewBrowser().GetStringAsync("/Doctors"));
        Assert.Equal(HttpStatusCode.NotFound, (await NewBrowser().GetAsync($"/Doctors/Photo/{profile.Id}")).StatusCode);

        // The doctor can log in and see their own photo; the admin approves.
        var doctor = await LoggedInAsync(NewBrowser(), email);
        Assert.Equal(HttpStatusCode.OK, (await doctor.GetAsync($"/Doctors/Photo/{profile.Id}")).StatusCode);
        var admin = await LoggedInAsync(NewBrowser(), IdentitySeeder.AdminEmail);
        token = await TokenFromAsync(admin, "/Admin/Doctors");
        AssertSaved(await PostFormAsync(admin, "/Admin/Approve", token, ("doctorId", profile.Id.ToString())), "Approve");

        var search = await NewBrowser().GetStringAsync("/Doctors?specialty=Cardiology");
        Assert.Contains("Dr. Smoke Signup", search);
        Assert.Contains($"/Doctors/Photo/{profile.Id}", search);
        var photo = await NewBrowser().GetAsync($"/Doctors/Photo/{profile.Id}");
        Assert.Equal(HttpStatusCode.OK, photo.StatusCode);
        Assert.Equal("image/png", photo.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task Doctor_sign_up_without_practice_details_or_with_a_fake_photo_is_refused()
    {
        var browser = NewBrowser();
        var token = await TokenFromAsync(browser, "/Account/Signup?role=Doctor");
        var missing = await PostMultipartAsync(browser, "/Account/Signup", token, null,
            ("Role", "Doctor"), ("FullName", "Dr. No Details"), ("Email", "no.details@medicare.test"),
            ("Password", "Smoke12345"), ("ConfirmPassword", "Smoke12345"));
        Assert.Equal(HttpStatusCode.OK, missing.StatusCode); // form shown again with the error

        var fake = await PostMultipartAsync(browser, "/Account/Signup", token, ("Photo", "not an image"u8.ToArray(), "x.png"),
            ("Role", "Doctor"), ("FullName", "Dr. Fake Photo"), ("Email", "fake.photo@medicare.test"),
            ("Password", "Smoke12345"), ("ConfirmPassword", "Smoke12345"),
            ("Specialty", "Cardiology"), ("ClinicAddress", "2 Smoke St"), ("ConsultationFee", "200"));
        Assert.Equal(HttpStatusCode.OK, fake.StatusCode);
        Assert.Contains("JPG, PNG or WebP", await fake.Content.ReadAsStringAsync());

        Assert.False(WithDb(db => db.Users.Any(u => u.Email == "no.details@medicare.test" || u.Email == "fake.photo@medicare.test")));
    }

    [Fact]
    public async Task Doctor_updates_profile_and_photo()
    {
        var doctor = await LoggedInAsync(NewBrowser(), DoctorEmail);
        var token = await TokenFromAsync(doctor, "/DoctorProfile");
        AssertSaved(await PostFormAsync(doctor, "/DoctorProfile/Save", token,
            ("specialty", "Cardiology"), ("clinicAddress", "12 Tahrir St, Cairo"), ("consultationFee", "400"),
            ("clinicPhone", "02 2222 2222"), ("yearsOfExperience", "15"), ("bio", "Twenty years of heart care.")), "Profile");
        AssertSaved(await PostMultipartAsync(doctor, "/DoctorProfile/UploadPhoto", token, ("photo", TinyPng, "me.png")), "Photo");

        var saved = WithDb(db => db.DoctorProfiles.AsNoTracking().Single(d => d.Id == _factory.DoctorId));
        Assert.Equal(15, saved.YearsOfExperience);
        Assert.Equal("02 2222 2222", saved.ClinicPhone);
        Assert.NotNull(saved.PhotoUpdatedAtUtc);
        Assert.Equal(HttpStatusCode.OK, (await NewBrowser().GetAsync($"/Doctors/Photo/{_factory.DoctorId}")).StatusCode);

        AssertSaved(await PostFormAsync(doctor, "/DoctorProfile/RemovePhoto", token), "Remove photo");
        Assert.Null(WithDb(db => db.DoctorProfiles.AsNoTracking().Single(d => d.Id == _factory.DoctorId).PhotoUpdatedAtUtc));
    }

    [Fact]
    public async Task Patient_rates_a_completed_visit_once_and_the_rating_shows()
    {
        var patient = await LoggedInAsync(NewBrowser(), PatientEmail);
        var id = await BookAsync(patient);

        // Can't rate before the visit is completed.
        var token = await TokenFromAsync(patient, "/MyAppointments");
        AssertSaved(await PostFormAsync(patient, "/MyAppointments/Rate", token,
            ("appointmentId", id.ToString()), ("rating", "5")), "Early rate");
        Assert.False(WithDb(db => db.DoctorReviews.Any(r => r.AppointmentId == id)));

        var doctor = await LoggedInAsync(NewBrowser(), DoctorEmail);
        var doctorToken = await TokenFromAsync(doctor, "/DoctorAppointments");
        AssertSaved(await PostFormAsync(doctor, "/DoctorAppointments/Confirm", doctorToken, ("appointmentId", id.ToString())), "Confirm");
        MoveToYesterday(id);
        AssertSaved(await PostFormAsync(doctor, "/DoctorAppointments/Complete", doctorToken, ("appointmentId", id.ToString())), "Complete");

        Assert.Contains("Rate your visit", await patient.GetStringAsync("/MyAppointments"));
        token = await TokenFromAsync(patient, "/MyAppointments");
        AssertSaved(await PostFormAsync(patient, "/MyAppointments/Rate", token,
            ("appointmentId", id.ToString()), ("rating", "4"), ("comment", "Very kind smoke doctor")), "Rate");
        AssertSaved(await PostFormAsync(patient, "/MyAppointments/Rate", token,
            ("appointmentId", id.ToString()), ("rating", "1")), "Rate again");

        var review = WithDb(db => db.DoctorReviews.AsNoTracking().Single(r => r.AppointmentId == id));
        Assert.Equal(4, review.Rating);
        Assert.Contains("You rated this visit", await patient.GetStringAsync("/MyAppointments"));
        Assert.Contains("Very kind smoke doctor",
            await patient.GetStringAsync($"/Appointments/Book?doctorId={_factory.DoctorId}"));
        Assert.Contains("vt-stars__count", await NewBrowser().GetStringAsync("/Doctors"));
    }

    [Fact]
    public async Task Doctor_can_sign_up_without_a_photo()
    {
        const string email = "no.photo@medicare.test";
        var browser = NewBrowser();
        var token = await TokenFromAsync(browser, "/Account/Signup?role=Doctor");
        var signup = await PostMultipartAsync(browser, "/Account/Signup", token, null,
            ("Role", "Doctor"), ("FullName", "Dr. No Photo"), ("Email", email),
            ("Password", "Smoke12345"), ("ConfirmPassword", "Smoke12345"),
            ("Specialty", "Dermatology"), ("ClinicAddress", "3 Smoke St"), ("ConsultationFee", "200"));
        Assert.Equal(HttpStatusCode.Redirect, signup.StatusCode);

        var profile = WithDb(db => db.DoctorProfiles.AsNoTracking().Single(d => d.User.Email == email));
        Assert.Null(profile.PhotoUpdatedAtUtc);
        Assert.False(WithDb(db => db.DoctorPhotos.Any(p => p.DoctorProfileId == profile.Id)));
    }

    // ---------- expired forms and persistent keys ----------

    [Fact]
    public async Task Expired_form_goes_back_to_its_page_with_a_message_instead_of_400()
    {
        var browser = NewBrowser();
        await browser.GetStringAsync("/Account/Login"); // sets the antiforgery cookie
        var login = await PostFormAsync(browser, "/Account/Login", "CfDJ8-stale-token-from-before-a-restart",
            ("Email", "nobody@medicare.test"), ("Password", "wrong"));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        Assert.Equal("/Account/Login", login.Headers.Location?.OriginalString);

        // Any other form returns to the page it was on (Referer).
        var admin = await LoggedInAsync(NewBrowser(), IdentitySeeder.AdminEmail);
        var request = new HttpRequestMessage(HttpMethod.Post, "/Admin/Approve")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["doctorId"] = "1", ["__RequestVerificationToken"] = "CfDJ8-stale"
            })
        };
        request.Headers.Referrer = new Uri(admin.BaseAddress!, "/Admin/Doctors");
        var approve = await admin.SendAsync(request);
        Assert.Equal(HttpStatusCode.Redirect, approve.StatusCode);
        Assert.Equal("/Admin/Doctors", approve.Headers.Location?.OriginalString);
        Assert.Contains("expired", await admin.GetStringAsync("/Admin/Doctors"));
    }

    [Fact]
    public async Task Data_protection_keys_are_stored_in_the_database()
    {
        await TokenFromAsync(NewBrowser(), "/Account/Login"); // creating a token needs a key
        Assert.True(WithDb(db => db.DataProtectionKeys.Any()));
    }
}

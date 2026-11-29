using MediCare.Data.Context;
using MediCare.Data.Entities;
using MediCare.Data.Repositories.Implementations;
using MediCare.Data.Repositories.Interfaces;
using MediCare.Data.Seed;
using Microsoft.AspNetCore.DataProtection;
using MediCare.Services.Implementations;
using MediCare.Services.Interfaces;
using MediCare.Web.Hubs;
using MediCare.Web.Infrastructure;
using MediCare.Web.Localization;
using MediCare.Web.Security;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

var builder = WebApplication.CreateBuilder(args);

// ASP.NET Core Identity
builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
{
    options.Password.RequiredLength = 6;
    options.Password.RequireDigit = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireNonAlphanumeric = false;
    options.User.RequireUniqueEmail = true;
})
.AddEntityFrameworkStores<ApplicationDbContext>()
.AddDefaultTokenProviders()
.AddClaimsPrincipalFactory<FullNameClaimsFactory>(); // puts FullName in the login cookie

// Google sign-in: only turned on when the keys exist. Keep them out of git:
//   dotnet user-secrets set "Authentication:Google:ClientId" "..." --project MediCare.Web
//   dotnet user-secrets set "Authentication:Google:ClientSecret" "..." --project MediCare.Web
var googleId = builder.Configuration["Authentication:Google:ClientId"];
var googleSecret = builder.Configuration["Authentication:Google:ClientSecret"];
if (!string.IsNullOrWhiteSpace(googleId) && !string.IsNullOrWhiteSpace(googleSecret))
{
    builder.Services.AddAuthentication().AddGoogle(options =>
    {
        options.ClientId = googleId;
        options.ClientSecret = googleSecret;
    });
}

// Email (password reset codes). See MediCare.Web/Infrastructure/SmtpEmailService.cs for the settings.
builder.Services.AddHttpClient<IEmailService, SmtpEmailService>();

// cookie paths
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/AccessDenied";
});

builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// Add services to the container.
// A form opened before a restart (or long ago) goes back to its page with a message instead of a bare 400.
// English / Arabic: strings come from Resources/SharedResource.ar.resx; the header toggle saves the choice in a cookie.
builder.Services.AddLocalization(options => options.ResourcesPath = "Resources");
builder.Services.AddSingleton<IStringLocalizer<MediCare.Web.SharedResource>, SharedLocalizer>();
// Write Arabic as text in the HTML instead of &#x...; codes (HTML-special characters are still escaped).
builder.Services.Configure<Microsoft.Extensions.WebEncoders.WebEncoderOptions>(options =>
    options.TextEncoderSettings = new System.Text.Encodings.Web.TextEncoderSettings(System.Text.Unicode.UnicodeRanges.All));
builder.Services.Configure<RequestLocalizationOptions>(Lang.Configure);
builder.Services.AddControllersWithViews(options => options.Filters.Add<MediCare.Web.Security.ExpiredFormFilter>())
    .AddDataAnnotationsLocalization(options =>
        options.DataAnnotationLocalizerProvider = (_, factory) => factory.Create(typeof(MediCare.Web.SharedResource)));
builder.Services.AddOptions<MvcOptions>().Configure<IStringLocalizerFactory>((options, factory) =>
    Lang.LocalizeModelBinding(options.ModelBindingMessageProvider, factory.Create(typeof(MediCare.Web.SharedResource))));

// Keep the Data Protection keys in the database. Without this the shared host makes new keys on every
// restart (the free plan restarts when idle), which logs everyone out and breaks every open form (HTTP 400).
builder.Services.AddDataProtection()
    .PersistKeysToDbContext<ApplicationDbContext>()
    .SetApplicationName("MediCare.Web");

builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddScoped<IDoctorService, DoctorService>();

builder.Services.AddScoped<IAvailabilityService, AvailabilityService>();

builder.Services.AddScoped<IAppointmentService, AppointmentService>();

builder.Services.AddScoped<IPrescriptionService, PrescriptionService>();

builder.Services.AddScoped<IMedicalRecordService, MedicalRecordService>();

builder.Services.AddScoped<IAuthService, AuthService>();

builder.Services.AddHttpContextAccessor();

builder.Services.AddScoped<ICurrentUser, CurrentUser>();

// Notifications: in-app + live (SignalR) + email + SMS, and the 24-hour reminder job.
builder.Services.AddSignalR();
builder.Services.AddScoped<IRealtimeNotifier, SignalRNotifier>();
builder.Services.AddHttpClient<ISmsSender, TwilioSmsSender>();
builder.Services.AddScoped<INotificationService, NotificationService>();
builder.Services.AddHostedService<ReminderBackgroundService>();

// Patient profile, medical documents, specializations, days off, admin and reports.
builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();
builder.Services.AddScoped<ISpecializationService, SpecializationService>();
builder.Services.AddScoped<IReviewService, ReviewService>();
builder.Services.AddScoped<IPatientProfileService, PatientProfileService>();
builder.Services.AddScoped<IMedicalDocumentService, MedicalDocumentService>();
builder.Services.AddScoped<ITimeOffService, TimeOffService>();
builder.Services.AddScoped<IAdminService, AdminService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<IActivityLogService, ActivityLogService>();
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community; // free for student / non-commercial use

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    using var scope = app.Services.CreateScope();
    var context = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await DbSeeder.SeedAsync(context);
    await IdentitySeeder.SeedAsync(scope.ServiceProvider);
}
else if (app.Environment.IsProduction() || app.Environment.IsStaging())
{
    // Hosted: roles must exist or patient sign-up fails. The first admin comes from
    // the SeedAdmin__Email / SeedAdmin__Password App Service settings (optional).
    using var scope = app.Services.CreateScope();

    // Shared hosts (MonsterASP.NET) give no shell to run "dotnet ef database update", so create or
    // update the schema here. Set Database:MigrateOnStartup to false to manage migrations by hand.
    if (builder.Configuration.GetValue("Database:MigrateOnStartup", true))
        await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Database.MigrateAsync();

    await ProductionSeeder.SeedAsync(scope.ServiceProvider,
        builder.Configuration["SeedAdmin:Email"], builder.Configuration["SeedAdmin:Password"]);

    // Optional showcase data (sample doctors, specializations, a test patient). The demo accounts use
    // Seed:DemoPassword, falling back to the SeedAdmin password.
    if (builder.Configuration.GetValue("Seed:DemoData", false))
        await ProductionSeeder.SeedDemoDataAsync(scope.ServiceProvider,
            builder.Configuration["Seed:DemoPassword"] ?? builder.Configuration["SeedAdmin:Password"] ?? "");
}
// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRequestLocalization();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapStaticAssets();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}")
    .WithStaticAssets();

app.MapHub<NotificationHub>("/hubs/notifications");

app.Run();

// Lets the UI tests (WebApplicationFactory<Program>) start the real app.
public partial class Program { }

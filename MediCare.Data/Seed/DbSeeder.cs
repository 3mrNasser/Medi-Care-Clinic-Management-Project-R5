using MediCare.Data.Context;
using MediCare.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace MediCare.Data.Seed;

public static class DbSeeder
{
    public const string TestPatientId = "test-patient-1";

    public static async Task SeedAsync(ApplicationDbContext context)
    {
        if (!await context.Users.AnyAsync(u => u.Id == TestPatientId))
        {
            context.Users.Add(new ApplicationUser
            {
                Id = TestPatientId,
                UserName = "patient.test@medicare.test",
                NormalizedUserName = "PATIENT.TEST@MEDICARE.TEST",
                Email = "patient.test@medicare.test",
                NormalizedEmail = "PATIENT.TEST@MEDICARE.TEST",
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString(),
                FullName = "Test Patient"
            });
            await context.SaveChangesAsync();
        }

        // Default specializations, plus any specialty doctors already use. Adds only the missing ones, so it also
        // fills a list that already had a few entries (e.g. one the admin added before seeding). Hidden ones stay hidden.
        var defaults = new[]
        {
            "Cardiology", "Dermatology", "Pediatrics", "Neurology", "Orthopedics", "Ophthalmology",
            "Internal Medicine", "Dentistry", "ENT", "Gynecology", "Psychiatry", "Urology"
        };
        var used = await context.DoctorProfiles.Where(d => d.Specialty != "").Select(d => d.Specialty).Distinct().ToListAsync();
        var existing = new HashSet<string>(await context.Specializations.Select(s => s.Name).ToListAsync(), StringComparer.OrdinalIgnoreCase);
        var missing = defaults.Union(used, StringComparer.OrdinalIgnoreCase).Where(n => !existing.Contains(n)).ToList();
        if (missing.Count > 0)
        {
            context.Specializations.AddRange(missing.Select(n => new Specialization { Name = n }));
            await context.SaveChangesAsync();
        }

        if (await context.DoctorProfiles.AnyAsync())
            return;

        var doctors = new[]
        {
            ("Dr. Ahmed Hassan", "ahmed.hassan@medicare.test", "Cardiology", "12 Tahrir St, Cairo", 400m, true),
            ("Dr. Sara Mostafa", "sara.mostafa@medicare.test", "Dermatology", "5 Nile Corniche, Giza", 300m, true),
            ("Dr. Omar Khaled", "omar.khaled@medicare.test", "Pediatrics", "8 El-Geish St, Alexandria", 250m, true),
            ("Dr. Mona Adel", "mona.adel@medicare.test", "Cardiology", "20 Mansoura St, Mansoura", 350m, false)
        };

        foreach (var (fullName, email, specialty, address, fee, approved) in doctors)
        {
            var user = new ApplicationUser
            {
                UserName = email,
                NormalizedUserName = email.ToUpperInvariant(),
                Email = email,
                NormalizedEmail = email.ToUpperInvariant(),
                EmailConfirmed = true,
                SecurityStamp = Guid.NewGuid().ToString(),
                FullName = fullName
            };

            context.Users.Add(user);
            context.DoctorProfiles.Add(new DoctorProfile
            {
                User = user,
                Specialty = specialty,
                ClinicAddress = address,
                ConsultationFee = fee,
                IsApproved = approved
            });
        }

        await context.SaveChangesAsync();
    }
}
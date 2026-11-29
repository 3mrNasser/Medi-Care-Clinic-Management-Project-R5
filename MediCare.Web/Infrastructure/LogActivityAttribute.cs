using System.Security.Claims;
using MediCare.Data.Enums;
using MediCare.Services.Interfaces;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace MediCare.Web.Infrastructure;

/// <summary>
/// Writes a line to the admin's activity log after the action succeeds (no exception and no TempData["Error"]).
/// The subject is read from the action's arguments before it runs, so a deleted item still has its name:
/// <c>appointmentId</c>, <c>doctorId</c>, <c>patientId</c>, or a specialization <c>id</c> / <c>name</c>;
/// <c>date</c> + <c>time</c> are added for bookings and reschedules.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LogActivityAttribute : Attribute, IAsyncActionFilter
{
    public LogActivityAttribute(ActivityAction action) => Action = action;

    public ActivityAction Action { get; }

    /// <summary>Name of a bool argument (e.g. "blocked"); when it is false, <see cref="OffAction"/> is logged instead.</summary>
    public string? Flag { get; init; }
    public ActivityAction OffAction { get; init; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var log = http.RequestServices.GetRequiredService<IActivityLogService>();
        var args = context.ActionArguments;
        var subject = await DescribeAsync(log, args);

        var executed = await next();
        if (executed.Exception is not null && !executed.ExceptionHandled)
            return;
        var tempData = http.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(http);
        if (tempData.ContainsKey("Error"))
            return; // the action reported a problem: nothing happened

        var action = Flag is not null && args.TryGetValue(Flag, out var flag) && flag is false ? OffAction : Action;
        var user = http.User;
        var role = new[] { "Admin", "Doctor", "Patient" }.FirstOrDefault(user.IsInRole);
        await log.LogAsync(user.FindFirstValue(ClaimTypes.NameIdentifier),
            user.FindFirstValue("FullName") ?? user.Identity?.Name ?? "", role, action, subject);
    }

    private static async Task<string?> DescribeAsync(IActivityLogService log, IDictionary<string, object?> args)
    {
        string? when = args.TryGetValue("date", out var d) && d is DateOnly date && args.TryGetValue("time", out var t) && t is TimeOnly time
            ? $"{date:yyyy-MM-dd} {time:HH:mm}"
            : null;

        if (args.TryGetValue("appointmentId", out var a) && a is int appointmentId)
        {
            var text = await log.DescribeAppointmentAsync(appointmentId) ?? $"#{appointmentId}";
            return when is null ? text : $"{text} ⇒ {when}";
        }
        if (args.TryGetValue("doctorId", out var doc) && doc is int doctorId)
        {
            var name = await log.DescribeDoctorAsync(doctorId) ?? $"#{doctorId}";
            return when is null ? name : $"{name} · {when}";
        }
        if (args.TryGetValue("patientId", out var p) && p is string patientId)
            return await log.DescribeUserAsync(patientId) ?? patientId;

        var newName = args.TryGetValue("name", out var n) ? (n as string)?.Trim() : null;
        if (args.TryGetValue("id", out var i) && i is int id)
        {
            var oldName = await log.DescribeSpecializationAsync(id) ?? $"#{id}";
            return string.IsNullOrEmpty(newName) || newName == oldName ? oldName : $"{oldName} → {newName}";
        }
        return newName;
    }
}

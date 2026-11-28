using System.Net;
using System.Net.Http.Json;
using System.Net.Mail;
using MediCare.Services.Interfaces;

namespace MediCare.Web.Infrastructure;

// Sends email. Two ways, picked by configuration (secrets go in user-secrets / CI, never in appsettings.json):
//   1) Brevo HTTP API (works on hosts that block outgoing SMTP, e.g. the free MonsterASP plan):
//      "Email": { "BrevoApiKey": "xkeysib-...", "From": "verified-sender@example.com" }
//   2) SMTP:
//      "Email": { "Host": "smtp.gmail.com", "Port": 587, "UserName": "...", "Password": "...", "From": "...", "EnableSsl": true }
// With neither configured:
//   - Development: the email (including any code) is written to the server log, so the flow can be tested.
//   - Other environments: nothing is sent and an error is logged (without the content).
public class SmtpEmailService : IEmailService
{
    private const string SenderName = "Vitala";

    private readonly HttpClient _http;
    private readonly IConfiguration _config;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<SmtpEmailService> _logger;

    public SmtpEmailService(HttpClient http, IConfiguration config, IWebHostEnvironment env, ILogger<SmtpEmailService> logger)
    {
        _http = http;
        _config = config;
        _env = env;
        _logger = logger;
    }

    public async Task SendAsync(string to, string subject, string htmlBody)
    {
        var section = _config.GetSection("Email");
        var from = section["From"] ?? section["UserName"] ?? "no-reply@vitala.local";

        try
        {
            if (!string.IsNullOrWhiteSpace(section["BrevoApiKey"]))
            {
                await SendWithBrevoAsync(section["BrevoApiKey"]!, from, to, subject, htmlBody);
                return;
            }

            var host = section["Host"];
            if (string.IsNullOrWhiteSpace(host))
            {
                if (_env.IsDevelopment())
                    _logger.LogWarning("Email is not configured (Email:Host / Email:BrevoApiKey). DEV ONLY, email to {To}: {Subject}\n{Body}", to, subject, htmlBody);
                else
                    _logger.LogError("Email is not configured (Email:Host / Email:BrevoApiKey); an email to {To} was not sent.", to);
                return;
            }

            using var message = new MailMessage
            {
                From = new MailAddress(from, SenderName),
                Subject = subject,
                Body = htmlBody,
                IsBodyHtml = true
            };
            message.To.Add(to);

            using var client = new SmtpClient(host, int.TryParse(section["Port"], out var port) ? port : 587)
            {
                EnableSsl = !bool.TryParse(section["EnableSsl"], out var ssl) || ssl,
                Credentials = string.IsNullOrEmpty(section["UserName"])
                    ? null
                    : new NetworkCredential(section["UserName"], section["Password"])
            };

            await client.SendMailAsync(message);
        }
        catch (Exception ex)
        {
            // Never break the page because email failed; the user can press "Resend code".
            _logger.LogError(ex, "Sending email to {To} failed.", to);
        }
    }

    private async Task SendWithBrevoAsync(string apiKey, string from, string to, string subject, string htmlBody)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.brevo.com/v3/smtp/email")
        {
            Content = JsonContent.Create(new
            {
                sender = new { name = SenderName, email = from },
                to = new[] { new { email = to } },
                subject,
                htmlContent = htmlBody
            })
        };
        request.Headers.Add("api-key", apiKey);

        using var response = await _http.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            _logger.LogError("Brevo refused the email to {To}: {Status} {Body}", to, (int)response.StatusCode, await response.Content.ReadAsStringAsync());
    }
}

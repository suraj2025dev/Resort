using System.Net;
using System.Net.Mail;
using GodValley.Application.Abstractions;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace GodValley.Infrastructure.Services;

public class NepalClock : IClock
{
    private static readonly TimeZoneInfo Zone = FindZone();

    private static TimeZoneInfo FindZone()
    {
        foreach (var id in new[] { "Asia/Kathmandu", "Nepal Standard Time" })
            if (TimeZoneInfo.TryFindSystemTimeZoneById(id, out var tz)) return tz;
        return TimeZoneInfo.CreateCustomTimeZone("NPT", TimeSpan.FromMinutes(345), "Nepal Time", "Nepal Time");
    }

    public DateTime UtcNow => DateTime.UtcNow;
    public DateTime LocalNow => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);
    public DateOnly Today => DateOnly.FromDateTime(LocalNow);
    public DateTime ToLocal(DateTime utc) => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);
}

/// <summary>Atomic counter per prefix stored in PostgreSQL, safe across concurrent requests.</summary>
public class CodeGenerator(AppDbContext db) : ICodeGenerator
{
    public async Task<string> NextAsync(string prefix, int digits = 6, CancellationToken cancellationToken = default)
    {
        var value = await db.Database.SqlQueryRaw<long>(
                """
                INSERT INTO code_sequences (prefix, last_value) VALUES ({0}, 1)
                ON CONFLICT (prefix) DO UPDATE SET last_value = code_sequences.last_value + 1
                RETURNING last_value AS "Value"
                """, prefix)
            .ToListAsync(cancellationToken);
        return prefix + value[0].ToString().PadLeft(digits, '0');
    }
}

public class SmtpOptions
{
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string? UserName { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "reservation@godvalley.com.np";
    public string FromName { get; set; } = "God Valley Resort";
}

/// <summary>Sends email through SMTP. When no SMTP host is configured, emails are written to the log instead.</summary>
public class SmtpEmailService(IOptions<SmtpOptions> options, ILogger<SmtpEmailService> logger) : IEmailService
{
    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.Host);

    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken cancellationToken = default)
    {
        var o = options.Value;
        if (string.IsNullOrWhiteSpace(o.Host))
        {
            logger.LogInformation("Email (SMTP not configured) to {To}: {Subject}", to, subject);
            // The body can hold personal details, so it is only logged when Debug logging is switched on for testing.
            logger.LogDebug("Email body: {Body}", htmlBody);
            return;
        }
        using var message = new MailMessage(new MailAddress(o.FromAddress, o.FromName), new MailAddress(to))
        {
            Subject = subject,
            Body = htmlBody,
            IsBodyHtml = true,
        };
        using var client = new SmtpClient(o.Host, o.Port) { EnableSsl = o.EnableSsl };
        if (!string.IsNullOrWhiteSpace(o.UserName)) client.Credentials = new NetworkCredential(o.UserName, o.Password);
        await client.SendMailAsync(message, cancellationToken);
    }
}

public class FileStorageOptions
{
    /// <summary>Physical folder that is served as /uploads (set by the web host to wwwroot/uploads by default).</summary>
    public string RootPath { get; set; } = "wwwroot/uploads";
    public string RequestPath { get; set; } = "/uploads";
    public long MaxBytes { get; set; } = 5 * 1024 * 1024;
}

public class LocalFileStorage(IOptions<FileStorageOptions> options) : IFileStorage
{
    private static readonly HashSet<string> Allowed = [".jpg", ".jpeg", ".png", ".webp", ".gif"];

    public async Task<string> SaveAsync(Stream content, string originalFileName, string folder, CancellationToken cancellationToken = default)
    {
        var ext = Path.GetExtension(originalFileName).ToLowerInvariant();
        if (!Allowed.Contains(ext)) throw new Domain.Common.DomainException("Only JPG, PNG, WEBP or GIF images can be uploaded.");
        var safeFolder = new string(folder.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        var dir = Path.Combine(options.Value.RootPath, safeFolder);
        Directory.CreateDirectory(dir);
        var name = $"{Guid.CreateVersion7():N}{ext}";
        await using (var file = File.Create(Path.Combine(dir, name)))
        {
            await content.CopyToAsync(file, cancellationToken);
            if (file.Length > options.Value.MaxBytes)
            {
                file.Close();
                File.Delete(Path.Combine(dir, name));
                throw new Domain.Common.DomainException($"Images must be smaller than {options.Value.MaxBytes / 1024 / 1024} MB.");
            }
        }
        return $"{options.Value.RequestPath}/{safeFolder}/{name}";
    }

    public Task DeleteAsync(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith(options.Value.RequestPath + "/")) return Task.CompletedTask;
        var relative = url[(options.Value.RequestPath.Length + 1)..].Replace('/', Path.DirectorySeparatorChar);
        var full = Path.GetFullPath(Path.Combine(options.Value.RootPath, relative));
        if (full.StartsWith(Path.GetFullPath(options.Value.RootPath)) && File.Exists(full)) File.Delete(full);
        return Task.CompletedTask;
    }
}

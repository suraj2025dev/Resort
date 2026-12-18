using System.ComponentModel.DataAnnotations;
using GodValley.Application.Abstractions;
using GodValley.Domain.Common;
using GodValley.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Settings;

public class SettingsService(IAppDbContext db)
{
    public async Task<ResortProfile> GetProfileAsync(CancellationToken ct = default)
    {
        var profile = await db.ResortProfiles.FirstOrDefaultAsync(ct);
        if (profile is not null) return profile;
        profile = new ResortProfile();
        db.ResortProfiles.Add(profile);
        await db.SaveChangesAsync(ct);
        return profile;
    }

    public async Task<TaxPolicy> GetTaxPolicyAsync(CancellationToken ct = default) => (await GetProfileAsync(ct)).TaxPolicy;

    public async Task UpdateProfileAsync(ResortProfileInput input, CancellationToken ct = default)
    {
        var profile = await GetProfileAsync(ct);
        profile.UpdateContact(input.Name, input.Address, input.Phones, input.InfoEmail, input.ReservationEmail, input.PanVatNumber,
            input.FacebookUrl, input.InstagramUrl, input.TripAdvisorUrl, input.MapEmbedUrl);
        profile.UpdateOperations(input.ServiceChargePercent / 100m, input.VatPercent / 100m, input.CheckInTime, input.CheckOutTime,
            input.RestaurantOpens, input.RestaurantCloses);
        await db.SaveChangesAsync(ct);
    }

    public static ResortProfileInput ToInput(ResortProfile p) => new()
    {
        Name = p.Name, Address = p.Address, Phones = p.Phones, InfoEmail = p.InfoEmail, ReservationEmail = p.ReservationEmail,
        PanVatNumber = p.PanVatNumber, FacebookUrl = p.FacebookUrl, InstagramUrl = p.InstagramUrl, TripAdvisorUrl = p.TripAdvisorUrl,
        MapEmbedUrl = p.MapEmbedUrl, ServiceChargePercent = p.ServiceChargeRate * 100, VatPercent = p.VatRate * 100,
        CheckInTime = p.CheckInTime, CheckOutTime = p.CheckOutTime, RestaurantOpens = p.RestaurantOpens, RestaurantCloses = p.RestaurantCloses,
    };

    public Task<List<CancellationReason>> ListCancellationReasonsAsync(CancellationScope? scope = null, CancellationToken ct = default) =>
        db.CancellationReasons
            .Where(r => scope == null || r.Scope == CancellationScope.Any || r.Scope == scope)
            .OrderBy(r => r.Code).ToListAsync(ct);

    public async Task SaveCancellationReasonAsync(Guid? id, string code, string reason, CancellationScope scope, CancellationToken ct = default)
    {
        if (await db.CancellationReasons.AnyAsync(r => r.Code == code.Trim().ToUpper() && r.Id != id, ct))
            throw new DomainException($"Code {code} is already used.");
        if (id is null) db.CancellationReasons.Add(new CancellationReason(code, reason, scope));
        else (await db.CancellationReasons.FirstAsync(r => r.Id == id, ct)).Update(code, reason, scope);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteCancellationReasonAsync(Guid id, CancellationToken ct = default)
    {
        var r = await db.CancellationReasons.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null) return;
        db.CancellationReasons.Remove(r);
        await db.SaveChangesAsync(ct);
    }
}

public class ResortProfileInput
{
    [Required, StringLength(150)] public string Name { get; set; } = "";
    public string? Address { get; set; }
    public string? Phones { get; set; }
    [EmailAddress] public string? InfoEmail { get; set; }
    [EmailAddress] public string? ReservationEmail { get; set; }
    public string? PanVatNumber { get; set; }
    public string? FacebookUrl { get; set; }
    public string? InstagramUrl { get; set; }
    public string? TripAdvisorUrl { get; set; }
    public string? MapEmbedUrl { get; set; }
    [Range(0, 50)] public decimal ServiceChargePercent { get; set; } = 10;
    [Range(0, 50)] public decimal VatPercent { get; set; } = 13;
    public TimeOnly CheckInTime { get; set; } = new(14, 0);
    public TimeOnly CheckOutTime { get; set; } = new(12, 0);
    public TimeOnly RestaurantOpens { get; set; } = new(7, 0);
    public TimeOnly RestaurantCloses { get; set; } = new(22, 0);
}

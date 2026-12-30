using GodValley.Application.Abstractions;
using GodValley.Application.Features.Customers;
using GodValley.Domain.Common;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Infrastructure.Identity;

public class CustomerDirectory(AppDbContext db, ICurrentUser user) : ICustomerDirectory
{
    public async Task<IReadOnlyList<CustomerDto>> FindAsync(string? codeEmailOrPhone, CancellationToken ct = default)
    {
        user.Demand("You don't have access to look up customers.", ICustomerDirectory.AnyOf);
        var search = CustomerSearch.Parse(codeEmailOrPhone)
                     ?? throw new DomainException("Enter a customer code such as GVC000012, or the full email or contact number.");
        // Only customer accounts have a code; staff logins never show up here.
        var q = db.Users.AsNoTracking().Where(u => u.CustomerCode != null);
        q = search.Code is { } code
            ? q.Where(u => u.CustomerCode == code)
            : search.Email is { } email ? q.Where(u => u.NormalizedEmail == email)
            : q.Where(u => u.PhoneDigits != null && u.PhoneDigits.EndsWith(search.PhoneEnding!));
        return (await q.OrderBy(u => u.CustomerCode).Take(10).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<IReadOnlyList<CustomerDto>> FindByContactAsync(string? email, string? phone, CancellationToken ct = default)
    {
        user.Demand("You don't have access to look up customers.", ICustomerDirectory.AnyOf);
        var (mail, ending) = (CustomerSearch.Parse(email)?.Email, CustomerSearch.Parse(phone)?.PhoneEnding);
        if (mail is null && ending is null) return [];
        return (await db.Users.AsNoTracking().Where(u => u.CustomerCode != null
                && ((mail != null && u.NormalizedEmail == mail) || (ending != null && u.PhoneDigits != null && u.PhoneDigits.EndsWith(ending))))
            .OrderBy(u => u.CustomerCode).Take(5).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<CustomerDto?> GetAsync(string? userId, CancellationToken ct = default) =>
        userId is null ? null
        : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.CustomerCode != null, ct) is { } u ? ToDto(u) : null;

    // A few wrong passwords lock an account for minutes; only a block by staff has no end.
    private static CustomerDto ToDto(ApplicationUser u) => new(u.Id, u.CustomerCode!, u.FullName, u.PhoneNumber, u.Email, u.Address, u.Country,
        u.City, u.ZipCode, u.LockoutEnd > DateTimeOffset.UtcNow.AddYears(1));
}

using GodValley.Application.Abstractions;
using GodValley.Application.Features.Customers;
using GodValley.Domain.Common;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Infrastructure.Identity;

public class CustomerDirectory(AppDbContext db, ICurrentUser user) : ICustomerDirectory
{
    public async Task<IReadOnlyList<CustomerDto>> FindAsync(string? codeOrPhone, CancellationToken ct = default)
    {
        user.Demand("You don't have access to look up customers.", ICustomerDirectory.AnyOf);
        var search = CustomerSearch.Parse(codeOrPhone)
                     ?? throw new DomainException("Enter a customer code such as GVC000012, or the full contact number.");
        // Only customer accounts have a code; staff logins never show up here.
        var q = db.Users.AsNoTracking().Where(u => u.CustomerCode != null);
        q = search.Code is { } code
            ? q.Where(u => u.CustomerCode == code)
            : q.Where(u => u.PhoneDigits != null && u.PhoneDigits.EndsWith(search.PhoneEnding!));
        return (await q.OrderBy(u => u.CustomerCode).Take(10).ToListAsync(ct)).Select(ToDto).ToList();
    }

    public async Task<CustomerDto?> GetAsync(string? userId, CancellationToken ct = default) =>
        userId is null ? null
        : await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.CustomerCode != null, ct) is { } u ? ToDto(u) : null;

    // A few wrong passwords lock an account for minutes; only a block by staff has no end.
    private static CustomerDto ToDto(ApplicationUser u) => new(u.Id, u.CustomerCode!, u.FullName, u.PhoneNumber, u.Email, u.Address, u.Country,
        u.City, u.ZipCode, u.LockoutEnd > DateTimeOffset.UtcNow.AddYears(1));
}

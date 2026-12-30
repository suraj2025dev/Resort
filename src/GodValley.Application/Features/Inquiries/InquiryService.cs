using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Customers;
using GodValley.Domain.Cms;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Inquiries;

/// <summary>Questions sent from the website. Staff answer them in the customer's chat, by phone or by email, and close them with a remark.</summary>
public class InquiryService(IAppDbContext db, ICustomerDirectory customers, ICurrentUser user, IClock clock)
{
    private const string Denied = "You don't have access to inquiries.";

    /// <summary>Anyone can ask. When a customer is signed in, the inquiry is linked to their account so staff can answer in the chat.</summary>
    public async Task SubmitAsync(string name, string email, string? phone, string? subject, string message, CancellationToken ct = default)
    {
        var customer = await customers.GetAsync(user.UserId, ct);
        db.Inquiries.Add(new Inquiry(name, email, phone, subject, message, customer?.UserId));
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<Inquiry>> ListAsync(bool? resolved, int page, int pageSize, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        var q = db.Inquiries.AsNoTracking();
        if (resolved is not null) q = q.Where(i => i.IsResolved == resolved);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(i => i.CreatedAtUtc).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<Inquiry>(rows, total, page, pageSize);
    }

    /// <summary>Unresolved inquiries of one customer, oldest first.</summary>
    public async Task<IReadOnlyList<Inquiry>> ListOpenForCustomerAsync(string customerUserId, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        return await db.Inquiries.AsNoTracking().Where(i => i.CustomerUserId == customerUserId && !i.IsResolved).OrderBy(i => i.CreatedAtUtc).ToListAsync(ct);
    }

    /// <summary>Closes an inquiry. The remark says what the conclusion was and is required.</summary>
    public async Task ResolveAsync(Guid id, InquiryAnswer answeredBy, string? remark, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        (await LoadAsync(id, ct)).Resolve(answeredBy, remark, user.ToActor().Name, clock.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    public async Task ReopenAsync(Guid id, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        (await LoadAsync(id, ct)).Reopen();
        await db.SaveChangesAsync(ct);
    }

    private async Task<Inquiry> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Inquiries.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Inquiry");
}

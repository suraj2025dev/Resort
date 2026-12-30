using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Customers;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Cms;
using GodValley.Domain.Common;
using GodValley.Domain.Notifications;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Cms;

/// <summary>Whether the person on the website can write a review now.</summary>
public enum ReviewAccess { SignIn, NotCustomer, Waiting, Allowed }

/// <summary>
/// Guest reviews. Customers write them on the website, signed in to their account; staff only choose which ones the website
/// shows and can't write or change any.
/// </summary>
public class ReviewService(IAppDbContext db, ICurrentUser user, ICustomerDirectory customers, NotificationService notifications, IClock clock)
{
    /// <summary>The customer's name is the one the website will show with the review.</summary>
    public async Task<(ReviewAccess Access, string? Name)> GetAccessAsync(CancellationToken ct = default)
    {
        if (user.UserId is null) return (ReviewAccess.SignIn, null);
        if (await CustomerAsync(ct) is not { } customer) return (ReviewAccess.NotCustomer, null);
        return (await HasWaitingAsync(customer.UserId, ct) ? ReviewAccess.Waiting : ReviewAccess.Allowed, customer.FullName);
    }

    public async Task SubmitAsync(string quote, int rating, CancellationToken ct = default)
    {
        var customer = await CustomerAsync(ct) ?? throw new DomainException("Please sign in to your customer account to write a review.");
        await db.RunExclusiveAsync("review:" + customer.UserId, async () =>
        {
            if (await HasWaitingAsync(customer.UserId, ct))
                throw new DomainException("We already have a new review from you. You can write another once we have read it.");
            db.Testimonials.Add(Testimonial.FromCustomer(customer.UserId, customer.FullName, quote, rating));
            await notifications.AddForPermissionAsync(Permissions.CmsManage, null, NotificationKind.Review,
                $"New review from {customer.FullName}: {rating} of 5 stars", quote, "admin/cms/gallery?tab=reviews", everyBranch: true, ct: ct);
            return await db.SaveChangesAsync(ct);
        }, ct);
    }

    public async Task SetShownAsync(Guid id, bool shown, CancellationToken ct = default)
    {
        DemandStaff();
        var review = await db.Testimonials.FirstOrDefaultAsync(t => t.Id == id, ct) ?? throw new NotFoundException("Review");
        review.SetShown(shown, clock.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        DemandStaff();
        if (await db.Testimonials.FirstOrDefaultAsync(t => t.Id == id, ct) is not { } review) return;
        db.Testimonials.Remove(review);
        await db.SaveChangesAsync(ct);
    }

    private void DemandStaff() => user.Demand("You don't have access to guest reviews.", Permissions.CmsManage);

    /// <summary>The signed-in customer. Staff are never one, also when their login has a customer code.</summary>
    private async Task<CustomerDto?> CustomerAsync(CancellationToken ct) =>
        !user.Can(Permissions.Backoffice) && await customers.GetAsync(user.UserId, ct) is { IsBlocked: false } customer ? customer : null;

    private Task<bool> HasWaitingAsync(string userId, CancellationToken ct) =>
        db.Testimonials.AnyAsync(t => t.CustomerUserId == userId && t.DecidedAtUtc == null, ct);
}

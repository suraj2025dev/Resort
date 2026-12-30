using GodValley.Application.Abstractions;
using GodValley.Application.Features.Cms;
using GodValley.Domain.Cms;
using GodValley.Domain.Common;
using GodValley.Infrastructure.Identity;
using GodValley.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Tests;

public class ReviewTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    private static int people;

    private async Task<string> AddUser(bool customer = true)
    {
        var n = Interlocked.Increment(ref people);
        var u = new ApplicationUser { UserName = $"person{n}", Email = $"person{n}@example.test", FullName = $"Person {n}", CustomerCode = customer ? $"GVC9{n:D5}" : null };
        await resort.Do(async (AppDbContext db) => { db.Users.Add(u); await db.SaveChangesAsync(); });
        return u.Id;
    }

    // A login without permissions: a customer when it has a customer code.
    private Task Write(string userId, string quote, int rating = 5) =>
        resort.AsStaff(userId, async (ReviewService s) => { await s.SubmitAsync(quote, rating); return true; });

    private Task<Testimonial> Find(string quote) => resort.Do((AppDbContext db) => db.Testimonials.AsNoTracking().SingleAsync(t => t.Quote == quote));
    private async Task<bool> OnWebsite(Guid id) => (await resort.AsVisitor((CmsService s) => s.ListTestimonialsAsync(true))).Any(t => t.Id == id);

    [Fact]
    public async Task A_customers_review_is_on_the_website_only_while_staff_show_it()
    {
        var customer = await AddUser();
        await Write(customer, "Lovely valley", 4);
        var review = await Find("Lovely valley");

        Assert.True(review.IsWaiting);
        Assert.Equal((4, customer), (review.Rating, review.CustomerUserId));
        Assert.StartsWith("Person", review.AuthorName);
        Assert.False(await OnWebsite(review.Id));

        await resort.Do((ReviewService s) => s.SetShownAsync(review.Id, true));
        Assert.True(await OnWebsite(review.Id));
        await resort.Do((ReviewService s) => s.SetShownAsync(review.Id, false));
        Assert.False(await OnWebsite(review.Id));
    }

    [Fact]
    public async Task Only_customers_can_write_a_review()
    {
        var staff = await AddUser(customer: false);

        await Assert.ThrowsAsync<DomainException>(() => Write(staff, "From staff"));
        await Assert.ThrowsAsync<DomainException>(() => resort.Do((ReviewService s) => s.SubmitAsync("From the admin", 5)));
        await Assert.ThrowsAsync<DomainException>(() => resort.AsVisitor(async (ReviewService s) => { await s.SubmitAsync("From nobody", 5); return true; }));

        Assert.Equal(ReviewAccess.NotCustomer, (await resort.AsStaff(staff, (ReviewService s) => s.GetAccessAsync())).Access);
        Assert.Equal(ReviewAccess.SignIn, (await resort.AsVisitor((ReviewService s) => s.GetAccessAsync())).Access);
    }

    [Fact]
    public async Task Customers_cannot_choose_what_the_website_shows()
    {
        var customer = await AddUser();
        await Write(customer, "Show me");
        var id = (await Find("Show me")).Id;

        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(customer, async (ReviewService s) => { await s.SetShownAsync(id, true); return true; }));
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(customer, async (ReviewService s) => { await s.DeleteAsync(id); return true; }));
        Assert.True((await Find("Show me")).IsWaiting);
    }

    [Fact]
    public async Task The_next_review_waits_until_staff_have_decided_on_the_last()
    {
        var customer = await AddUser();
        await Write(customer, "First visit");
        await Assert.ThrowsAsync<DomainException>(() => Write(customer, "Again"));

        await resort.Do(async (ReviewService s) => await s.SetShownAsync((await Find("First visit")).Id, false));

        await Write(customer, "Second visit");
    }

    [Theory]
    [InlineData(" ", 5)]
    [InlineData("No stars", 0)]
    [InlineData("Six stars", 6)]
    public async Task A_review_needs_words_and_one_to_five_stars(string quote, int rating)
    {
        var customer = await AddUser();
        await Assert.ThrowsAsync<DomainException>(() => Write(customer, quote, rating));
    }
}

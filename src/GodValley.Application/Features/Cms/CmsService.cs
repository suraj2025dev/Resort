using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Cms;
using GodValley.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Cms;

/// <summary>Website content managed from the Website CMS menu.</summary>
public class CmsService(IAppDbContext db)
{
    public static readonly string[] Pages = ["HOME", "ABOUT", "ROOMS", "PACKAGES", "RESTAURANT", "SERVICES", "CONTACT"];

    public async Task<Dictionary<string, ContentBlock>> GetPageAsync(string page, CancellationToken ct = default)
    {
        var blocks = await db.ContentBlocks.AsNoTracking().Where(b => b.Page == page.ToUpper()).OrderBy(b => b.DisplayOrder).ToListAsync(ct);
        return blocks.GroupBy(b => b.Key).ToDictionary(g => g.Key, g => g.First());
    }

    public Task<List<ContentBlock>> ListBlocksAsync(string page, CancellationToken ct = default) =>
        db.ContentBlocks.AsNoTracking().Where(b => b.Page == page.ToUpper()).OrderBy(b => b.DisplayOrder).ThenBy(b => b.Key).ToListAsync(ct);

    public async Task UpdateBlockAsync(Guid id, string? title, string? subtitle, string? body, string? image, CancellationToken ct = default)
    {
        var block = await db.ContentBlocks.FirstOrDefaultAsync(b => b.Id == id, ct) ?? throw new NotFoundException("Content");
        block.Update(title, subtitle, body, image);
        await db.SaveChangesAsync(ct);
    }

    public Task<List<GalleryImage>> ListGalleryAsync(bool activeOnly, CancellationToken ct = default) =>
        db.GalleryImages.AsNoTracking().Where(g => !activeOnly || g.IsActive).OrderBy(g => g.DisplayOrder).ToListAsync(ct);

    public async Task AddGalleryImageAsync(string url, string? caption, string category, CancellationToken ct = default)
    {
        var order = await db.GalleryImages.Select(g => (int?)g.DisplayOrder).MaxAsync(ct) ?? 0;
        db.GalleryImages.Add(new GalleryImage(url, caption, category, order + 1));
        await db.SaveChangesAsync(ct);
    }

    public async Task UpdateGalleryImageAsync(Guid id, string? caption, string category, int order, bool isActive, CancellationToken ct = default)
    {
        var g = await db.GalleryImages.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Image");
        g.Update(caption, category, order, isActive);
        await db.SaveChangesAsync(ct);
    }

    public async Task<string?> DeleteGalleryImageAsync(Guid id, CancellationToken ct = default)
    {
        var g = await db.GalleryImages.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (g is null) return null;
        db.GalleryImages.Remove(g);
        await db.SaveChangesAsync(ct);
        return g.Url;
    }

    public Task<List<Testimonial>> ListTestimonialsAsync(bool activeOnly, CancellationToken ct = default) =>
        db.Testimonials.AsNoTracking().Where(t => !activeOnly || t.IsActive).OrderByDescending(t => t.CreatedAtUtc).ToListAsync(ct);

    public async Task SaveTestimonialAsync(Guid? id, string author, string quote, int rating, bool isActive, CancellationToken ct = default)
    {
        if (id is null) db.Testimonials.Add(new Testimonial(author, quote, rating));
        else (await db.Testimonials.FirstAsync(t => t.Id == id, ct)).Update(author, quote, rating, isActive);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteTestimonialAsync(Guid id, CancellationToken ct = default)
    {
        var t = await db.Testimonials.FirstOrDefaultAsync(x => x.Id == id, ct);
        if (t is null) return;
        db.Testimonials.Remove(t);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Subscribes an email to the newsletter. Subscribing twice is harmless.</summary>
    public async Task SubscribeAsync(string email, CancellationToken ct = default)
    {
        var normalized = (email ?? "").Trim().ToLowerInvariant();
        var existing = await db.NewsletterSubscribers.FirstOrDefaultAsync(s => s.Email == normalized, ct);
        if (existing is not null) existing.Resubscribe();
        else db.NewsletterSubscribers.Add(new NewsletterSubscriber(normalized));
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<NewsletterSubscriber>> ListSubscribersAsync(string? search, int page, int pageSize, CancellationToken ct = default)
    {
        var q = db.NewsletterSubscribers.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(s => s.Email.Contains(search.Trim().ToLower()));
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(s => s.CreatedAtUtc).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<NewsletterSubscriber>(rows, total, page, pageSize);
    }

    public async Task SetSubscriberActiveAsync(Guid id, bool active, CancellationToken ct = default)
    {
        var s = await db.NewsletterSubscribers.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Subscriber");
        if (active) s.Resubscribe(); else s.Unsubscribe();
        await db.SaveChangesAsync(ct);
    }

    public async Task SubmitInquiryAsync(string name, string email, string? phone, string? subject, string message, CancellationToken ct = default)
    {
        db.Inquiries.Add(new Inquiry(name, email, phone, subject, message));
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<Inquiry>> ListInquiriesAsync(bool? resolved, int page, int pageSize, CancellationToken ct = default)
    {
        var q = db.Inquiries.AsNoTracking();
        if (resolved is not null) q = q.Where(i => i.IsResolved == resolved);
        var total = await q.CountAsync(ct);
        var rows = await q.OrderByDescending(i => i.CreatedAtUtc).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<Inquiry>(rows, total, page, pageSize);
    }

    public Task<int> CountOpenInquiriesAsync(CancellationToken ct = default) => db.Inquiries.CountAsync(i => !i.IsResolved, ct);

    public async Task ResolveInquiryAsync(Guid id, string? note, bool resolved, CancellationToken ct = default)
    {
        var i = await db.Inquiries.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Inquiry");
        if (resolved) i.Resolve(note); else i.Reopen();
        await db.SaveChangesAsync(ct);
    }
}

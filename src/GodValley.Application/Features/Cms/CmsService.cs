using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Domain.Cms;
using GodValley.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace GodValley.Application.Features.Cms;

/// <summary>Website content managed from the Website CMS menu.</summary>
public class CmsService(IAppDbContext db)
{
    /// <summary>One page of the website, with the standard content for everything that was not edited.</summary>
    public async Task<SitePage> GetPageAsync(string page, CancellationToken ct = default)
    {
        var def = SiteCatalog.Page(page);
        var saved = await db.ContentBlocks.AsNoTracking().Where(b => b.Page == def.Key).ToListAsync(ct);
        return SitePage.Build(def, saved);
    }

    /// <summary>Text size of all public pages, in percent of the size in the design.</summary>
    public async Task<int> GetTextSizeAsync(CancellationToken ct = default) =>
        SiteTextSize.Parse(await db.ContentBlocks.AsNoTracking().Where(b => b.Page == SiteTextSize.Page && b.Section == null && b.Key == SiteTextSize.Key)
            .Select(b => b.Title).FirstOrDefaultAsync(ct));

    public async Task SaveTextSizeAsync(int percent, CancellationToken ct = default)
    {
        if (SiteTextSize.Choices.All(c => c.Percent != percent)) throw new DomainException("Choose one of the text sizes in the list.");
        var value = percent.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var block = await db.ContentBlocks.FirstOrDefaultAsync(b => b.Page == SiteTextSize.Page && b.Section == null && b.Key == SiteTextSize.Key, ct);
        if (block is null) db.ContentBlocks.Add(new ContentBlock(SiteTextSize.Page, SiteTextSize.Key, value, null, null, null));
        else block.Update(value, null, null, null);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Saves the text, picture and button of a section.</summary>
    public async Task SaveSectionAsync(string page, string key, SiteText text, bool hidden, CancellationToken ct = default)
    {
        var block = await SectionBlockAsync(SiteCatalog.Section(page, key), ct);
        block.Update(text.Title, text.Subtitle, text.Body, text.Image);
        block.SetLink(text.LinkText, text.LinkUrl);
        block.SetHidden(hidden);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Puts a section and its list back to the standard content.</summary>
    public async Task ResetSectionAsync(string page, string key, CancellationToken ct = default)
    {
        var def = SiteCatalog.Section(page, key);
        db.ContentBlocks.RemoveRange(await db.ContentBlocks
            .Where(b => b.Page == def.Page && (b.Section == def.Key || (b.Section == null && b.Key == def.Key))).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Adds an entry to a section's list, or saves an existing one when <paramref name="entry"/> says which.</summary>
    public async Task SaveItemAsync(string page, string key, SiteItemRef? entry, SiteText text, bool hidden, CancellationToken ct = default)
    {
        var (def, items) = await OwnItemsAsync(page, key, ct);
        ContentBlock item;
        if (entry is not null)
        {
            item = Find(items, entry);
            item.Update(text.Title, text.Subtitle, text.Body, text.Image);
        }
        else
        {
            if (items.Count >= def.List!.Max) throw new DomainException($"This section can have at most {def.List.Max} entries.");
            item = NewItem(def, text, items.Count == 0 ? 0 : items.Max(b => b.DisplayOrder) + 1);
            db.ContentBlocks.Add(item);
        }
        if (string.IsNullOrWhiteSpace(item.Title) && string.IsNullOrWhiteSpace(item.Body) && string.IsNullOrWhiteSpace(item.Image))
            throw new DomainException("Fill in at least one field.");
        item.SetLink(text.LinkText, text.LinkUrl);
        item.SetHidden(hidden);
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteItemAsync(string page, string key, SiteItemRef entry, CancellationToken ct = default)
    {
        var (_, items) = await OwnItemsAsync(page, key, ct);
        var item = Find(items, entry);
        db.ContentBlocks.Remove(item);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Moves an entry one place up or down in its list.</summary>
    public async Task MoveItemAsync(string page, string key, SiteItemRef entry, bool up, CancellationToken ct = default)
    {
        var (_, items) = await OwnItemsAsync(page, key, ct);
        var item = Find(items, entry);
        var index = items.IndexOf(item);
        var target = Math.Clamp(index + (up ? -1 : 1), 0, items.Count - 1);
        items.RemoveAt(index);
        items.Insert(target, item);
        for (var i = 0; i < items.Count; i++) items[i].MoveTo(i);
        await db.SaveChangesAsync(ct);
    }

    private async Task<ContentBlock> SectionBlockAsync(SiteSectionDef def, CancellationToken ct)
    {
        var block = await db.ContentBlocks.FirstOrDefaultAsync(b => b.Page == def.Page && b.Section == null && b.Key == def.Key, ct);
        if (block is not null) return block;
        var d = def.Default;
        block = new ContentBlock(def.Page, def.Key, d.Title, d.Subtitle, d.Body, d.Image);
        block.SetLink(d.LinkText, d.LinkUrl);
        db.ContentBlocks.Add(block);
        return block;
    }

    /// <summary>
    /// The entries of a list, ready to change. The standard entries exist only in the code, so the first change copies them to
    /// the database; from then on the list is exactly what the resort made of it, also when that is nothing.
    /// </summary>
    private async Task<(SiteSectionDef Def, List<ContentBlock> Items)> OwnItemsAsync(string page, string key, CancellationToken ct)
    {
        var def = SiteCatalog.Section(page, key);
        if (def.List is null) throw new DomainException("This section has no list.");
        var items = (await db.ContentBlocks.Where(b => b.Page == def.Page && b.Section == def.Key).ToListAsync(ct))
            .OrderBy(b => b.DisplayOrder).ThenBy(b => b.CreatedAtUtc).ToList();
        var section = await SectionBlockAsync(def, ct);
        if (items.Count == 0 && !section.HasOwnItems)
        {
            items = def.List.Defaults.Select((d, i) => NewItem(def, d, i)).ToList();
            db.ContentBlocks.AddRange(items);
        }
        section.KeepOwnItems();
        return (def, items);
    }

    private static ContentBlock NewItem(SiteSectionDef def, SiteText text, int order)
    {
        var item = new ContentBlock(def.Page, $"{def.Key}-{Guid.NewGuid():N}", text.Title, text.Subtitle, text.Body, text.Image, order, def.Key);
        item.SetLink(text.LinkText, text.LinkUrl);
        return item;
    }

    private static ContentBlock Find(List<ContentBlock> items, SiteItemRef entry) =>
        (entry.Id is { } id ? items.FirstOrDefault(b => b.Id == id) : items.ElementAtOrDefault(entry.Index)) ?? throw new NotFoundException("Entry");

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

    /// <summary>Changes the text of a photo. Its place, and whether it is shown, stay as they are.</summary>
    public async Task DescribeGalleryImageAsync(Guid id, string? caption, string category, CancellationToken ct = default)
    {
        var g = await db.GalleryImages.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Image");
        g.Update(caption, category, g.DisplayOrder, g.IsActive);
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

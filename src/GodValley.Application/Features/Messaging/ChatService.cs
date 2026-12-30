using System.Net;
using GodValley.Application.Abstractions;
using GodValley.Application.Common;
using GodValley.Application.Features.Customers;
using GodValley.Application.Features.Notifications;
using GodValley.Domain.Common;
using GodValley.Domain.Messaging;
using GodValley.Domain.Notifications;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace GodValley.Application.Features.Messaging;

/// <summary>Limits for photos and videos in chats.</summary>
public static class ChatLimits
{
    public const long ImageBytes = 10 * 1024 * 1024;
    public const long VideoBytes = 50 * 1024 * 1024;
    /// <summary>What one customer can send in 24 hours, because anyone can open an account. Staff have no such limit.</summary>
    public const long CustomerBytesPerDay = 200 * 1024 * 1024;
}

public sealed record ConversationRowDto(Guid Id, string CustomerUserId, string CustomerName, string CustomerCode, string? Preview, bool LastFromCustomer,
    DateTime? LastMessageAtUtc, int Unread);

/// <param name="Messages">The newest messages, oldest first.</param>
/// <param name="HasEarlier">There are older messages than the ones listed.</param>
/// <param name="OtherSideReadAtUtc">Up to when the other side has read the chat.</param>
public sealed record ChatDto(Guid Id, string CustomerUserId, string CustomerName, string CustomerCode, IReadOnlyList<ChatMessage> Messages, bool HasEarlier,
    DateTime? OtherSideReadAtUtc);

/// <summary>
/// The chat between a registered customer and the resort. Customers only ever reach their own chat, through the methods with
/// Mine in their name; all others need the permission to answer customers.
/// </summary>
public class ChatService(IAppDbContext db, ICustomerDirectory customers, NotificationService notifications, IChatFileStore files, IEmailService email,
    ILogger<ChatService> logger, ICurrentUser user, IClock clock)
{
    private const string Denied = "You don't have access to customer messages.";
    private const string NoAccount = "Only customer accounts can write to the resort here.";

    // The customer's side ---------------------------------------------------

    /// <summary>The signed-in customer's chat, or null while nothing was written.</summary>
    public async Task<ChatDto?> GetMineAsync(int take, CancellationToken ct = default)
    {
        var userId = user.UserId;
        var chat = userId is null ? null : await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.CustomerUserId == userId, ct);
        return chat is null ? null : await ToDtoAsync(chat, take, asCustomer: true, ct);
    }

    public async Task SendMineAsync(string? text, IReadOnlyList<ChatFile> attachments, CancellationToken ct = default)
    {
        var me = await MeAsync(ct);
        await EnsureDailyLimitAsync(me.UserId, attachments.Sum(f => f.Size), ct);
        var chat = await GetOrCreateAsync(me, ct);
        // Staff get one notification when a customer starts writing, not one for each message.
        var alreadyWaiting = await UnreadIn(chat, fromCustomer: true).AnyAsync(ct);
        Add(chat, new ChatMessage(chat.Id, true, me.UserId, me.FullName, text, attachments, clock.UtcNow));
        if (!alreadyWaiting)
            await notifications.AddForPermissionAsync(Permissions.MessagesReply, null, NotificationKind.Message, $"Message from {me.FullName}",
                chat.LastMessagePreview, Link(chat), everyBranch: true, ct: ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task MarkMineReadAsync(DateTime upToUtc, CancellationToken ct = default)
    {
        var userId = user.UserId;
        if (userId is null || await db.Conversations.FirstOrDefaultAsync(c => c.CustomerUserId == userId, ct) is not { } chat) return;
        if (chat.MarkRead(byCustomer: true, upToUtc)) await db.SaveChangesAsync(ct);
    }

    public async Task<int> CountMyUnreadAsync(CancellationToken ct = default)
    {
        var userId = user.UserId;
        return userId is null ? 0 : await db.ChatMessages.CountAsync(m => !m.FromCustomer
            && db.Conversations.Any(c => c.Id == m.ConversationId && c.CustomerUserId == userId && (c.CustomerReadAtUtc == null || m.SentAtUtc > c.CustomerReadAtUtc)), ct);
    }

    // The resort's side -----------------------------------------------------

    /// <summary>All chats, the ones with unread messages first.</summary>
    public async Task<PagedResult<ConversationRowDto>> ListAsync(string? search, int page, int pageSize, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        var q = db.Conversations.AsNoTracking().Where(c => c.LastMessageAtUtc != null);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().TrimStart('#').ToLower();
            q = q.Where(c => c.CustomerName.ToLower().Contains(s) || c.CustomerCode.ToLower().Contains(s));
        }
        var total = await q.CountAsync(ct);
        var rows = await q.Select(c => new
            {
                Chat = c,
                Unread = db.ChatMessages.Count(m => m.ConversationId == c.Id && m.FromCustomer && (c.StaffReadAtUtc == null || m.SentAtUtc > c.StaffReadAtUtc)),
            })
            .OrderByDescending(x => x.Unread > 0).ThenByDescending(x => x.Chat.LastMessageAtUtc).Page(page, pageSize).ToListAsync(ct);
        return new PagedResult<ConversationRowDto>(rows.Select(x => new ConversationRowDto(x.Chat.Id, x.Chat.CustomerUserId, x.Chat.CustomerName, x.Chat.CustomerCode,
            x.Chat.LastMessagePreview, x.Chat.LastFromCustomer, x.Chat.LastMessageAtUtc, x.Unread)).ToList(), total, page, pageSize);
    }

    /// <summary>Customers with unread messages.</summary>
    public async Task<int> CountWaitingAsync(CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        return await db.Conversations.CountAsync(c => db.ChatMessages.Any(m => m.ConversationId == c.Id && m.FromCustomer
            && (c.StaffReadAtUtc == null || m.SentAtUtc > c.StaffReadAtUtc)), ct);
    }

    public async Task<ChatDto?> GetAsync(Guid id, int take, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        var chat = await db.Conversations.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
        return chat is null ? null : await ToDtoAsync(chat, take, asCustomer: false, ct);
    }

    /// <summary>The chat with a customer, started if there is none yet.</summary>
    public async Task<Guid> OpenAsync(string customerUserId, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        return (await GetOrCreateAsync(await CustomerAsync(customerUserId, ct), ct)).Id;
    }

    /// <summary>Brings an inquiry of a registered customer into their chat, once, so it can be answered there.</summary>
    public async Task<Guid> OpenInquiryAsync(Guid inquiryId, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        var inquiry = await db.Inquiries.AsNoTracking().FirstOrDefaultAsync(i => i.Id == inquiryId, ct) ?? throw new NotFoundException("Inquiry");
        if (inquiry.CustomerUserId is null) throw new DomainException("This person has no customer account. Please call or email them.");
        var customer = await CustomerAsync(inquiry.CustomerUserId, ct);
        var chat = await GetOrCreateAsync(customer, ct);
        if (await db.ChatMessages.AnyAsync(m => m.InquiryId == inquiryId, ct)) return chat.Id;
        var text = $"Inquiry of {clock.ToLocal(inquiry.CreatedAtUtc):dd MMM yyyy}{(inquiry.Subject is null ? "" : $": {inquiry.Subject}")}\n\n{inquiry.Message}";
        Add(chat, new ChatMessage(chat.Id, true, customer.UserId, customer.FullName, text, [], clock.UtcNow, inquiryId));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            // Someone else brought it in at the same moment; anything else is a real failure.
            if (!await db.ChatMessages.AsNoTracking().AnyAsync(m => m.InquiryId == inquiryId, ct)) throw;
        }
        return chat.Id;
    }

    /// <param name="chatUrl">Address of the customer's chat, for the email that tells them about the answer.</param>
    public async Task SendAsync(Guid conversationId, string? text, IReadOnlyList<ChatFile> attachments, string chatUrl, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        var chat = await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId, ct) ?? throw new NotFoundException("Chat");
        var customer = await CustomerAsync(chat.CustomerUserId, ct);
        chat.SetCustomer(customer.FullName, customer.Code);
        var alreadyWaiting = await UnreadIn(chat, fromCustomer: false).AnyAsync(ct);
        var me = user.ToActor();
        Add(chat, new ChatMessage(chat.Id, false, me.UserId ?? "system", me.Name, text, attachments, clock.UtcNow));
        await db.SaveChangesAsync(ct);
        if (!alreadyWaiting) await TryEmailAsync(customer, chatUrl, ct);
    }

    public async Task MarkReadAsync(Guid conversationId, DateTime upToUtc, CancellationToken ct = default)
    {
        user.Demand(Denied, Permissions.MessagesReply);
        if (await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId, ct) is not { } chat || !chat.MarkRead(byCustomer: false, upToUtc)) return;
        // Whoever has the chat open doesn't need the notification about it any more.
        var (userId, link) = (user.UserId, Link(chat));
        foreach (var n in await db.StaffNotifications.Where(n => n.UserId == userId && n.Link == link && n.ReadAtUtc == null).ToListAsync(ct)) n.MarkRead(clock.UtcNow);
        await db.SaveChangesAsync(ct);
    }

    // Photos and videos -----------------------------------------------------

    /// <summary>Stores a photo or video that is about to be sent.</summary>
    public async Task<ChatFile> UploadAsync(Stream content, string fileName, long size, CancellationToken ct = default)
    {
        if (!user.Can(Permissions.MessagesReply)) await EnsureDailyLimitAsync((await MeAsync(ct)).UserId, size, ct);
        return await files.SaveAsync(content, fileName, ct);
    }

    /// <summary>Removes uploaded files that were not sent after all.</summary>
    public async Task DiscardAsync(IReadOnlyList<ChatFile> unsent, CancellationToken ct = default)
    {
        foreach (var f in unsent)
            if (!await db.ChatMessages.AnyAsync(m => m.Attachments.Any(a => a.Key == f.Key), ct)) files.Delete(f.Key);
    }

    /// <summary>A file from a chat, if the signed-in person is that customer or may answer customers.</summary>
    public async Task<ChatAttachment?> FindFileAsync(Guid id, CancellationToken ct = default)
    {
        var userId = user.UserId;
        var staff = user.Can(Permissions.MessagesReply);
        if (userId is null && !staff) return null;
        return await db.ChatMessages.AsNoTracking()
            .Where(m => staff || db.Conversations.Any(c => c.Id == m.ConversationId && c.CustomerUserId == userId))
            .SelectMany(m => m.Attachments).FirstOrDefaultAsync(a => a.Id == id, ct);
    }

    private static string Link(Conversation chat) => $"admin/messages/{chat.Id}";

    private void Add(Conversation chat, ChatMessage message)
    {
        db.ChatMessages.Add(message);
        chat.Received(message);
    }

    private IQueryable<ChatMessage> UnreadIn(Conversation chat, bool fromCustomer)
    {
        var read = fromCustomer ? chat.StaffReadAtUtc : chat.CustomerReadAtUtc;
        return db.ChatMessages.Where(m => m.ConversationId == chat.Id && m.FromCustomer == fromCustomer && (read == null || m.SentAtUtc > read));
    }

    private async Task<ChatDto> ToDtoAsync(Conversation chat, int take, bool asCustomer, CancellationToken ct)
    {
        var newest = await db.ChatMessages.AsNoTracking().Include(m => m.Attachments.OrderBy(a => a.DisplayOrder))
            .Where(m => m.ConversationId == chat.Id).OrderByDescending(m => m.SentAtUtc).ThenByDescending(m => m.Id).Take(take + 1).ToListAsync(ct);
        return new ChatDto(chat.Id, chat.CustomerUserId, chat.CustomerName, chat.CustomerCode, newest.Take(take).Reverse().ToList(), newest.Count > take,
            asCustomer ? chat.StaffReadAtUtc : chat.CustomerReadAtUtc);
    }

    /// <summary>Saved before anything is written to it, so two first messages at the same moment end up in one chat.</summary>
    private async Task<Conversation> GetOrCreateAsync(CustomerDto customer, CancellationToken ct)
    {
        var chat = await db.Conversations.FirstOrDefaultAsync(c => c.CustomerUserId == customer.UserId, ct)
                   ?? await db.RunExclusiveAsync("chat:" + customer.UserId, async () =>
                   {
                       if (await db.Conversations.FirstOrDefaultAsync(c => c.CustomerUserId == customer.UserId, ct) is { } other) return other;
                       var started = new Conversation(customer.UserId, customer.FullName, customer.Code);
                       db.Conversations.Add(started);
                       await db.SaveChangesAsync(ct);
                       return started;
                   }, ct);
        chat.SetCustomer(customer.FullName, customer.Code);
        return chat;
    }

    private async Task<CustomerDto> MeAsync(CancellationToken ct) => await customers.GetAsync(user.UserId, ct) ?? throw new DomainException(NoAccount);

    private async Task<CustomerDto> CustomerAsync(string userId, CancellationToken ct) =>
        await customers.GetAsync(userId, ct) ?? throw new NotFoundException("Customer");

    private async Task EnsureDailyLimitAsync(string customerUserId, long adding, CancellationToken ct)
    {
        if (adding == 0) return;
        var since = clock.UtcNow.AddDays(-1);
        var sent = await db.ChatMessages.Where(m => m.FromCustomer && m.SenderUserId == customerUserId && m.SentAtUtc > since)
            .SelectMany(m => m.Attachments).SumAsync(a => (long?)a.Size, ct) ?? 0;
        if (sent + adding > ChatLimits.CustomerBytesPerDay)
            throw new DomainException($"You can send up to {ChatLimits.CustomerBytesPerDay / 1024 / 1024} MB of photos and videos a day. Please send the rest tomorrow.");
    }

    /// <summary>One email when the first unread answer arrives. It doesn't repeat what was written, because the chat is private.</summary>
    private async Task TryEmailAsync(CustomerDto customer, string chatUrl, CancellationToken ct)
    {
        if (customer.Email is null) return;
        try
        {
            await email.SendAsync(customer.Email, "You have a new message from God Valley Resort", $"""
                <p>Dear {WebUtility.HtmlEncode(customer.FullName)}, our team has written to you.</p>
                <p><a href="{WebUtility.HtmlEncode(chatUrl)}">Read and answer the message</a> in your account on our website.</p>
                """, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not email a customer about a new message");
        }
    }
}

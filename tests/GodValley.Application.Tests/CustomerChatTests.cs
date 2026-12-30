using GodValley.Application.Features.Inquiries;
using GodValley.Application.Features.Messaging;
using GodValley.Domain.Cms;
using GodValley.Domain.Common;
using GodValley.Domain.Messaging;
using GodValley.Infrastructure.Identity;
using GodValley.Infrastructure.Persistence;
using GodValley.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace GodValley.Application.Tests;

public class CustomerChatTests(ResortDatabase resort) : IClassFixture<ResortDatabase>
{
    private const string Url = "https://example.test/chat";
    private static int customers;

    private async Task<string> CustomerAsync(string name = "Asha Rai")
    {
        var n = Interlocked.Increment(ref customers);
        var u = new ApplicationUser { UserName = $"guest{n}", Email = $"guest{n}@example.test", FullName = name, CustomerCode = $"GVC9{n:00000}" };
        await resort.Do(async (AppDbContext db) => { db.Users.Add(u); await db.SaveChangesAsync(); });
        return u.Id;
    }

    /// <summary>As the customer: a login without any staff permission.</summary>
    private Task WriteAsync(string customer, string? text, params ChatFile[] files) =>
        resort.AsStaff(customer, async (ChatService s) => { await s.SendMineAsync(text, files); return true; });

    private async Task<ChatDto> MineAsync(string customer) => (await resort.AsStaff(customer, (ChatService s) => s.GetMineAsync(50)))!;

    private static ChatFile Photo(long size = 1000) => new($"{Guid.NewGuid():N}.jpg", "pool.jpg", ChatFileKind.Image, "image/jpeg", size);

    [Fact]
    public async Task Both_sides_see_the_whole_history_in_order()
    {
        var asha = await CustomerAsync();
        await WriteAsync(asha, "Is the pool open?", Photo());
        var id = (await MineAsync(asha)).Id;
        await resort.Do((ChatService s) => s.SendAsync(id, "Yes, until 8 pm", [], Url));
        await WriteAsync(asha, "Thank you");

        var mine = await MineAsync(asha);
        Assert.Equal([("Is the pool open?", true), ("Yes, until 8 pm", false), ("Thank you", true)], mine.Messages.Select(m => (m.Text!, m.FromCustomer)));
        Assert.Equal("pool.jpg", Assert.Single(mine.Messages[0].Attachments).Name);
        Assert.Equal(mine.Messages.Select(m => m.Id), (await resort.Do((ChatService s) => s.GetAsync(id, 50)))!.Messages.Select(m => m.Id));

        var newest = await resort.Do((ChatService s) => s.GetAsync(id, 2));
        Assert.True(newest!.HasEarlier);
        Assert.Equal(["Yes, until 8 pm", "Thank you"], newest.Messages.Select(m => m.Text));
    }

    [Fact]
    public async Task Unread_messages_are_counted_until_the_other_side_reads_them()
    {
        var asha = await CustomerAsync("Unread Asha");
        await WriteAsync(asha, "One");
        await WriteAsync(asha, "Two");
        var chat = await MineAsync(asha);
        async Task<int> Waiting() => (await resort.Do((ChatService s) => s.ListAsync("Unread Asha", 1, 10))).Items.Single().Unread;
        Assert.Equal(2, await Waiting());
        await resort.Do((ChatService s) => s.MarkReadAsync(chat.Id, chat.Messages[0].SentAtUtc));
        Assert.Equal(1, await Waiting());
        await resort.Do((ChatService s) => s.MarkReadAsync(chat.Id, chat.Messages[1].SentAtUtc));
        Assert.Equal(0, await Waiting());

        await resort.Do((ChatService s) => s.SendAsync(chat.Id, "Hello", [], Url));
        Assert.Equal(1, await resort.AsStaff(asha, (ChatService s) => s.CountMyUnreadAsync()));
    }

    [Fact]
    public async Task Customers_reach_only_their_own_chat_and_files()
    {
        var (asha, bikram) = (await CustomerAsync(), await CustomerAsync("Bikram"));
        await WriteAsync(asha, null, Photo());
        var chat = await MineAsync(asha);
        var file = chat.Messages[0].Attachments[0].Id;

        Assert.Null(await resort.AsStaff(bikram, (ChatService s) => s.GetMineAsync(50)));
        Assert.Null(await resort.AsStaff(bikram, (ChatService s) => s.FindFileAsync(file)));
        Assert.Null(await resort.AsVisitor((ChatService s) => s.FindFileAsync(file)));
        Assert.NotNull(await resort.AsStaff(asha, (ChatService s) => s.FindFileAsync(file)));
        Assert.NotNull(await resort.Do((ChatService s) => s.FindFileAsync(file)));
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(bikram, (ChatService s) => s.GetAsync(chat.Id, 50)));
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(bikram, (ChatService s) => s.ListAsync(null, 1, 10)));
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(bikram, async (ChatService s) => { await s.SendAsync(chat.Id, "Hi", [], Url); return true; }));
        await Assert.ThrowsAsync<DomainException>(() => resort.AsStaff(bikram, (InquiryService s) => s.ListAsync(null, 1, 10)));
    }

    [Fact]
    public async Task First_messages_at_the_same_moment_share_one_chat()
    {
        var asha = await CustomerAsync();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(i => WriteAsync(asha, $"Message {i}")));
        Assert.Equal(5, (await MineAsync(asha)).Messages.Count);
    }

    [Fact]
    public async Task A_message_needs_text_or_a_file_and_a_customer_has_a_daily_limit()
    {
        var asha = await CustomerAsync();
        await Assert.ThrowsAsync<DomainException>(() => WriteAsync(asha, "  "));
        await Assert.ThrowsAsync<DomainException>(() => WriteAsync(asha, "Six", Enumerable.Range(0, 6).Select(_ => Photo()).ToArray()));
        await WriteAsync(asha, null, Photo(ChatLimits.CustomerBytesPerDay));
        await Assert.ThrowsAsync<DomainException>(() => WriteAsync(asha, null, Photo()));
        await WriteAsync(asha, "Text is still fine");
        await Assert.ThrowsAsync<DomainException>(() => WriteAsync("not-a-customer", "Hi"));
    }

    [Fact]
    public async Task A_customers_inquiry_is_brought_into_the_chat_once_and_resolved_there()
    {
        var asha = await CustomerAsync();
        await resort.AsStaff(asha, async (InquiryService s) => { await s.SubmitAsync("Asha", "asha@example.test", null, "Wedding", "Can we book the garden?"); return true; });
        var inquiry = Assert.Single(await resort.Do((InquiryService s) => s.ListOpenForCustomerAsync(asha)));

        var ids = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => resort.Do((ChatService s) => s.OpenInquiryAsync(inquiry.Id))));
        Assert.Single(ids.Distinct());
        var message = Assert.Single((await MineAsync(asha)).Messages);
        Assert.Contains("Can we book the garden?", message.Text);

        await Assert.ThrowsAsync<DomainException>(() => resort.Do((InquiryService s) => s.ResolveAsync(inquiry.Id, InquiryAnswer.Message, " ")));
        await resort.Do((InquiryService s) => s.ResolveAsync(inquiry.Id, InquiryAnswer.Message, "Garden booked for 3 March"));
        Assert.Empty(await resort.Do((InquiryService s) => s.ListOpenForCustomerAsync(asha)));
    }

    [Fact]
    public async Task A_visitors_inquiry_has_no_chat()
    {
        await resort.AsVisitor(async (InquiryService s) => { await s.SubmitAsync("Visitor", "visitor@example.test", null, "No account", "Hello"); return true; });
        var id = await resort.Do((AppDbContext db) => db.Inquiries.Where(i => i.Subject == "No account").Select(i => i.Id).SingleAsync());
        await Assert.ThrowsAsync<DomainException>(() => resort.Do((ChatService s) => s.OpenInquiryAsync(id)));
    }

    [Fact]
    public async Task Files_are_recognised_by_their_content_and_limited_in_size()
    {
        var folder = Directory.CreateTempSubdirectory("chat").FullName;
        try
        {
            var store = new ChatFileStore(Options.Create(new ChatFileOptions { RootPath = folder }));
            byte[] jpg = [0xFF, 0xD8, 0xFF, 0xE0, .. new byte[100]];
            byte[] mp4 = [0, 0, 0, 0x18, .. "ftypisom"u8, .. new byte[100]];
            byte[] heic = [0, 0, 0, 0x18, .. "ftypheic"u8, .. new byte[100]];

            var photo = await store.SaveAsync(new MemoryStream(jpg), "../../pool.exe");
            Assert.Equal((ChatFileKind.Image, "image/jpeg", "pool.exe", (long)jpg.Length), (photo.Kind, photo.ContentType, photo.Name, photo.Size));
            Assert.EndsWith(".jpg", photo.Key);
            Assert.Equal(jpg, await File.ReadAllBytesAsync(store.PathOf(photo.Key)!));
            Assert.Equal("video/mp4", (await store.SaveAsync(new MemoryStream(mp4), "pool.mp4")).ContentType);

            await Assert.ThrowsAsync<DomainException>(() => store.SaveAsync(new MemoryStream(heic), "pool.jpg"));
            await Assert.ThrowsAsync<DomainException>(() => store.SaveAsync(new MemoryStream("<script>alert(1)</script>"u8.ToArray()), "pool.jpg"));
            await Assert.ThrowsAsync<DomainException>(() => store.SaveAsync(new MemoryStream([.. jpg, .. new byte[ChatLimits.ImageBytes]]), "big.jpg"));
            Assert.Equal(2, Directory.GetFiles(folder).Length);
            Assert.Null(store.PathOf("../" + photo.Key));
        }
        finally { Directory.Delete(folder, true); }
    }
}

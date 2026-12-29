using GodValley.Application.Abstractions;
using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Restaurant;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Rooms;
using GodValley.Infrastructure;
using GodValley.Infrastructure.Persistence;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace GodValley.Application.Tests;

/// <summary>
/// The application's services on a PostgreSQL database that is made for one test class and dropped afterwards. The server is
/// GODVALLEY_TEST_DB, or localhost with the development login.
/// </summary>
public sealed class ResortDatabase : IAsyncLifetime
{
    private ServiceProvider services = null!;
    private int rooms;

    public DateOnly Today => services.GetRequiredService<IClock>().Today;
    public Guid DishId { get; private set; }

    public async Task InitializeAsync()
    {
        var connection = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("GODVALLEY_TEST_DB")
            ?? "Host=localhost;Port=5432;Username=postgres;Password=postgres") { Database = $"godvalley_test_{Guid.NewGuid():N}", Pooling = false };
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connection.ConnectionString, ["Seed:DemoData"] = "false",
        }).Build();
        services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddLogging().AddApplication().AddInfrastructure(config)
            .AddIdentityStores().AddTokenProvider<EmailTokenProvider<Infrastructure.Identity.ApplicationUser>>(TokenOptions.DefaultProvider).Services
            .AddScoped<ICurrentUser, TestUser>().AddSingleton<IBookingLinks, NoLinks>().BuildServiceProvider();
        await Do((DbSeeder s) => s.SeedAsync());
        await Do(async (AppDbContext db) =>
        {
            var category = new FoodCategory("Mains", "MN");
            var dish = new Dish("Dal bhat", category.Id, 400);
            db.AddRange(category, dish);
            await db.SaveChangesAsync();
            DishId = dish.Id;
        });
    }

    public async Task DisposeAsync()
    {
        await Do((AppDbContext db) => db.Database.EnsureDeletedAsync());
        await services.DisposeAsync();
    }

    /// <summary>Runs one operation in its own scope, as the site does.</summary>
    public async Task<T> Do<TService, T>(Func<TService, Task<T>> work) where TService : notnull
    {
        await using var scope = services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    public async Task Do<TService>(Func<TService, Task> work) where TService : notnull
    {
        await using var scope = services.CreateAsyncScope();
        await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>The same for someone on the website who is not signed in.</summary>
    public async Task<T> AsVisitor<TService, T>(Func<TService, Task<T>> work) where TService : notnull
    {
        await using var scope = services.CreateAsyncScope();
        ((TestUser)scope.ServiceProvider.GetRequiredService<ICurrentUser>()).IsVisitor = true;
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>The same for a staff member with an ordinary role, who has no permissions of note.</summary>
    public async Task<T> AsStaff<TService, T>(string userId, Func<TService, Task<T>> work) where TService : notnull
    {
        await using var scope = services.CreateAsyncScope();
        ((TestUser)scope.ServiceProvider.GetRequiredService<ICurrentUser>()).StaffUserId = userId;
        return await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    /// <summary>A room of its own type, so tests don't compete for rooms.</summary>
    public async Task<Guid> AddRoomAsync(decimal rate = 3000)
    {
        var n = Interlocked.Increment(ref rooms);
        return await Do(async (AppDbContext db) =>
        {
            var type = new Room($"T{n}", $"Type {n}");
            var unit = type.AddUnit($"R{n}", null, null, new RoomDetails(rate, 2, 1));
            db.Add(type);
            await db.SaveChangesAsync();
            return unit.Id;
        });
    }

    public Task<Guid> BookAsync(Guid roomId, DateOnly checkIn, DateOnly checkOut) => Do(async (BookingService s) => (await s.PlaceAsync(new PlaceBookingCommand
    {
        Source = BookingSource.FrontDesk, Guest = new GuestInput { FullName = "Test Guest", Email = "guest@example.test", Phone = "9800000000" },
        CheckIn = checkIn, CheckOut = checkOut, Rooms = [new BookingRoomRequest { RoomId = roomId, Adults = 1 }],
    })).Id);

    /// <summary>A guest who is checked in for one night, after paying the advance.</summary>
    public async Task<Booking> StayAsync(Func<Booking, decimal>? advance = null)
    {
        var id = await BookAsync(await AddRoomAsync(), Today, Today.AddDays(1));
        if (advance is not null)
        {
            var amount = advance(await BookingAsync(id));
            await Do((BookingService s) => s.RecordPaymentAsync(id, amount, PaymentMethod.Cash));
        }
        await Do((BookingService s) => s.CheckInAsync(id));
        return await BookingAsync(id);
    }

    public async Task<Booking> BookingAsync(Guid id) => (await Do((BookingService s) => s.GetAsync(id)))!;

    /// <summary>A served room-service order.</summary>
    public async Task<Guid> RoomServiceAsync(Booking booking)
    {
        var id = await Do((FoodOrderService s) => s.OrderForRoomAsync(booking.Id, booking.Rooms.First().RoomNumbers, null, [new OrderItemRequest(DishId, 2)]));
        await Do((FoodOrderService s) => s.ServeAllAsync(id));
        return id;
    }

    public Task<List<Invoice>> PaidInvoicesAsync(Guid sourceId) => Do((AppDbContext db) => db.Invoices.AsNoTracking()
        .Where(i => (i.BookingId == sourceId || i.FoodOrderId == sourceId) && i.Status == InvoiceStatus.Paid).ToListAsync());

    /// <summary>The administrator, unless it is made a visitor or a staff member.</summary>
    private sealed class TestUser : ICurrentUser
    {
        public bool IsVisitor { get; set; }
        public string? StaffUserId { get; set; }
        public string? UserId => StaffUserId;
        public string? UserName => IsVisitor ? null : "admin";
        public string? DisplayName => IsVisitor ? null : "Admin";
        public bool IsInRole(string role) => !IsVisitor && StaffUserId is null && role == Roles.Admin;
        public bool Can(string permission) => !IsVisitor && StaffUserId is null;
        public bool IsBranchLimited => false;
        public Guid? BranchId => null;
    }

    private sealed class NoLinks : IBookingLinks
    {
        public string ViewUrl(string bookingCode) => "https://example.test/" + bookingCode;
        public bool IsValid(string bookingCode, string? token) => false;
    }
}

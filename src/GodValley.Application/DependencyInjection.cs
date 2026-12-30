using GodValley.Application.Features.Billing;
using GodValley.Application.Features.Bookings;
using GodValley.Application.Features.Branches;
using GodValley.Application.Features.Cms;
using GodValley.Application.Features.Dashboard;
using GodValley.Application.Features.Inquiries;
using GodValley.Application.Features.Inventory;
using GodValley.Application.Features.Messaging;
using GodValley.Application.Features.Notifications;
using GodValley.Application.Features.Packages;
using GodValley.Application.Features.Restaurant;
using GodValley.Application.Features.Rooms;
using GodValley.Application.Features.Settings;
using GodValley.Application.Features.Staff;
using GodValley.Application.Features.Tasks;
using Microsoft.Extensions.DependencyInjection;

namespace GodValley.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<SettingsService>();
        services.AddScoped<BranchService>();
        services.AddScoped<RoomService>();
        services.AddScoped<AvailabilityService>();
        services.AddScoped<BookingService>();
        services.AddSingleton<OnlineBookingLimiter>();
        services.AddScoped<GodValley.Application.Features.Audit.ActivityLogService>();
        services.AddScoped<PackageService>();
        services.AddScoped<MenuService>();
        services.AddScoped<TableReservationService>();
        services.AddScoped<FoodOrderService>();
        services.AddScoped<BillingService>();
        services.AddScoped<StaffService>();
        services.AddScoped<StaffRoleService>();
        services.AddScoped<NotificationService>();
        services.AddScoped<TaskService>();
        services.AddScoped<TaskReminderService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<PurchaseService>();
        services.AddScoped<StockRequestService>();
        services.AddScoped<CmsService>();
        services.AddScoped<InquiryService>();
        services.AddScoped<ChatService>();
        services.AddScoped<ReviewService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<GodValley.Application.Features.Customers.CustomerHistoryService>();
        return services;
    }
}

using System.Text.Json;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using GodValley.Domain.Billing;
using GodValley.Domain.Bookings;
using GodValley.Domain.Cms;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using GodValley.Domain.Packages;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Rooms;
using GodValley.Domain.Settings;
using GodValley.Domain.Staff;
using GodValley.Domain.Tasks;
using GodValley.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace GodValley.Infrastructure.Persistence.Configurations;

internal static class ConfigExtensions
{
    public static void Contact<T>(this ComplexPropertyBuilder<ContactDetails> b)
    {
        b.Property(c => c.FullName).HasMaxLength(200).IsRequired();
        b.Property(c => c.Email).HasMaxLength(200);
        b.Property(c => c.Phone).HasMaxLength(30);
        b.Property(c => c.AlternatePhone).HasMaxLength(30);
        b.Property(c => c.Address).HasMaxLength(300);
        b.Property(c => c.Country).HasMaxLength(100);
        b.Property(c => c.City).HasMaxLength(100);
        b.Property(c => c.ZipCode).HasMaxLength(20);
        b.Property(c => c.PanVatNumber).HasMaxLength(30);
    }
}

public class ApplicationUserConfig : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> b)
    {
        b.Property(x => x.CustomerCode).HasMaxLength(30);
        b.HasIndex(x => x.CustomerCode).IsUnique();
        b.Property(x => x.PhoneDigits).HasComputedColumnSql("""regexp_replace("PhoneNumber", '[^0-9]', '', 'g')""", stored: true);
    }
}

public class CodeSequenceConfig : IEntityTypeConfiguration<CodeSequence>
{
    public void Configure(EntityTypeBuilder<CodeSequence> b)
    {
        b.ToTable("code_sequences");
        b.HasKey(x => x.Prefix);
        b.Property(x => x.Prefix).HasColumnName("prefix").HasMaxLength(10);
        b.Property(x => x.LastValue).HasColumnName("last_value");
    }
}

public class RoomConfig : IEntityTypeConfiguration<Room>
{
    public void Configure(EntityTypeBuilder<Room> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.HasMany(x => x.Units).WithOne().HasForeignKey(u => u.RoomId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Units).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public class RoomUnitConfig : IEntityTypeConfiguration<RoomUnit>
{
    public void Configure(EntityTypeBuilder<RoomUnit> b)
    {
        // Two branches may both have a room 101.
        b.HasIndex(x => new { x.BranchId, x.RoomNumber }).IsUnique();
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Description).HasMaxLength(4000);
        b.Ignore(x => x.MaxGuests);
        b.Ignore(x => x.IsUsable);
    }
}

public class PackageConfig : IEntityTypeConfiguration<Package>
{
    public void Configure(EntityTypeBuilder<Package> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Description).HasMaxLength(6000);
        b.Ignore(x => x.Duration);
        b.Ignore(x => x.CoverImage);
        b.Ignore(x => x.PricePerPerson);
        b.Ignore(x => x.IncludesRooms);
        b.Ignore(x => x.Contents);
        b.Property(x => x.PricedForGuests).HasDefaultValue(2);
        // The price depends on the items, so they are always loaded with the package.
        b.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.PackageId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

public class PackageItemConfig : IEntityTypeConfiguration<PackageItem>
{
    public void Configure(EntityTypeBuilder<PackageItem> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Title).HasMaxLength(150);
        b.Ignore(x => x.Label);
    }
}

public class BookingPackageItemConfig : IEntityTypeConfiguration<BookingPackageItem>
{
    public void Configure(EntityTypeBuilder<BookingPackageItem> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Title).HasMaxLength(150);
        b.Ignore(x => x.Label);
    }
}

public class AdditionalServiceConfig : IEntityTypeConfiguration<AdditionalService>
{
    public void Configure(EntityTypeBuilder<AdditionalService> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Description).HasMaxLength(3000);
        b.Ignore(x => x.UnitLabel);
    }
}

public class BookingConfig : IEntityTypeConfiguration<Booking>
{
    public void Configure(EntityTypeBuilder<Booking> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.CustomerUserId);
        b.HasIndex(x => x.Status);
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.SetNull);
        b.Property(x => x.SpecialRequest).HasMaxLength(2000);
        b.Property(x => x.InternalNote).HasMaxLength(2000);
        b.Property(x => x.CancellationRemarks).HasMaxLength(1000);
        b.ComplexProperty(x => x.Guest, c => c.Contact<Booking>());
        b.ComplexProperty(x => x.Stay, s =>
        {
            s.Property(p => p.CheckIn).HasColumnName("CheckIn");
            s.Property(p => p.CheckOut).HasColumnName("CheckOut");
        });
        b.HasMany(x => x.Rooms).WithOne().HasForeignKey(r => r.BookingId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Services).WithOne().HasForeignKey(s => s.BookingId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Rooms).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Navigation(x => x.Services).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.HasMany(x => x.Payments).WithOne().HasForeignKey(p => p.BookingId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Payments).UsePropertyAccessMode(PropertyAccessMode.Field);
        // Totals depend on the package items, so they are always loaded with the booking.
        b.HasMany(x => x.PackageItems).WithOne().HasForeignKey(i => i.BookingId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.PackageItems).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
        b.Ignore(x => x.HasPackage);
        b.Ignore(x => x.PackageContents);
        foreach (var name in new[] { nameof(Booking.Nights), nameof(Booking.TotalAdults), nameof(Booking.TotalChildren), nameof(Booking.TotalGuests),
                     nameof(Booking.TotalRoomCount), nameof(Booking.RoomsTotal), nameof(Booking.PackageTotal), nameof(Booking.ServicesTotal),
                     nameof(Booking.Subtotal), nameof(Booking.Price), nameof(Booking.GrandTotal), nameof(Booking.BalanceDue), nameof(Booking.IsActive), nameof(Booking.IsOnHold) })
            b.Ignore(name);
        b.Property(x => x.ServiceChargeRate).HasPrecision(6, 4);
        b.Property(x => x.VatRate).HasPrecision(6, 4);
    }
}

public class BookingRoomConfig : IEntityTypeConfiguration<BookingRoom>
{
    public void Configure(EntityTypeBuilder<BookingRoom> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasMany(x => x.Units).WithOne().HasForeignKey(u => u.BookingRoomId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Units).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Ignore(x => x.RoomNumbers);
        b.Ignore(x => x.ChargedQuantity);
        b.HasIndex(x => x.RoomId);
    }
}

public class BookingRoomUnitConfig : IEntityTypeConfiguration<BookingRoomUnit>
{
    public void Configure(EntityTypeBuilder<BookingRoomUnit> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.HasIndex(x => x.RoomUnitId);
    }
}

public class BookingServiceLineConfig : IEntityTypeConfiguration<BookingServiceLine>
{
    public void Configure(EntityTypeBuilder<BookingServiceLine> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Ignore(x => x.LineTotal);
    }
}

public class FoodCategoryConfig : IEntityTypeConfiguration<FoodCategory>
{
    public void Configure(EntityTypeBuilder<FoodCategory> b) { b.HasIndex(x => x.ShortCode).IsUnique(); }
}

public class DishConfig : IEntityTypeConfiguration<Dish>
{
    public void Configure(EntityTypeBuilder<Dish> b)
    {
        b.Property(x => x.Description).HasMaxLength(1000);
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class DiningTableConfig : IEntityTypeConfiguration<DiningTable>
{
    public void Configure(EntityTypeBuilder<DiningTable> b)
    {
        b.HasIndex(x => new { x.BranchId, x.ShortCode }).IsUnique();
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class TableReservationConfig : IEntityTypeConfiguration<TableReservation>
{
    public void Configure(EntityTypeBuilder<TableReservation> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.Date);
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.SetNull);
        b.Property(x => x.SpecialRequest).HasMaxLength(2000);
        b.ComplexProperty(x => x.Guest, c => c.Contact<TableReservation>());
        b.Ignore(x => x.IsActive);
    }
}

public class FoodOrderConfig : IEntityTypeConfiguration<FoodOrder>
{
    public void Configure(EntityTypeBuilder<FoodOrder> b)
    {
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.Status);
        b.HasIndex(x => x.BookingId);
        b.Property(x => x.Note).HasMaxLength(1000);
        b.Property(x => x.CancellationRemarks).HasMaxLength(1000);
        b.HasMany(x => x.Items).WithOne().HasForeignKey(i => i.FoodOrderId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Ignore(x => x.Total);
        b.Ignore(x => x.IsOpen);
    }
}

public class FoodOrderItemConfig : IEntityTypeConfiguration<FoodOrderItem>
{
    public void Configure(EntityTypeBuilder<FoodOrderItem> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Ignore(x => x.LineTotal);
    }
}

public class InvoiceConfig : IEntityTypeConfiguration<Invoice>
{
    public void Configure(EntityTypeBuilder<Invoice> b)
    {
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(x => x.InvoiceNumber).IsUnique();
        b.HasIndex(x => x.IssuedAtUtc);
        b.ComplexProperty(x => x.BillTo, c => c.Contact<Invoice>());
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(x => x.Charges).WithOne().HasForeignKey(l => l.InvoiceId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Navigation(x => x.Charges).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Ignore(x => x.AmountDue);
        b.Property(x => x.ServiceChargeRate).HasPrecision(6, 4);
        b.Property(x => x.VatRate).HasPrecision(6, 4);
        b.Property(x => x.DiscountPercent).HasPrecision(6, 2);
        b.Property(x => x.Remarks).HasMaxLength(1000);
    }
}

public class InvoiceLineConfig : IEntityTypeConfiguration<InvoiceLine>
{
    public void Configure(EntityTypeBuilder<InvoiceLine> b) { b.Property(x => x.Id).ValueGeneratedNever(); b.Property(x => x.Quantity).HasPrecision(12, 3); }
}

public class InvoiceChargeConfig : IEntityTypeConfiguration<InvoiceCharge>
{
    public void Configure(EntityTypeBuilder<InvoiceCharge> b) => b.Property(x => x.Id).ValueGeneratedNever();
}

public class BranchConfig : IEntityTypeConfiguration<Branch>
{
    public void Configure(EntityTypeBuilder<Branch> b)
    {
        b.Ignore(x => x.IsPublic);
        b.Property(x => x.MapEmbedUrl).HasMaxLength(1000);
        b.Property(x => x.ShowOnWebsite).HasDefaultValue(true).HasSentinel(true);
    }
}
public class DepartmentConfig : IEntityTypeConfiguration<Department> { public void Configure(EntityTypeBuilder<Department> b) { b.HasIndex(x => x.Code).IsUnique(); } }
public class DesignationConfig : IEntityTypeConfiguration<Designation> { public void Configure(EntityTypeBuilder<Designation> b) { b.HasIndex(x => x.Code).IsUnique(); } }

public class StaffRoleConfig : IEntityTypeConfiguration<StaffRole> { public void Configure(EntityTypeBuilder<StaffRole> b) { b.HasIndex(x => x.Name).IsUnique(); } }

public class StaffNotificationConfig : IEntityTypeConfiguration<GodValley.Domain.Notifications.StaffNotification>
{
    public void Configure(EntityTypeBuilder<GodValley.Domain.Notifications.StaffNotification> b)
    {
        b.HasIndex(x => new { x.UserId, x.CreatedAtUtc });
    }
}

public class StaffMemberConfig : IEntityTypeConfiguration<StaffMember>
{
    public void Configure(EntityTypeBuilder<StaffMember> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.Email).IsUnique();
        b.HasIndex(x => x.UserId);
        b.Property(x => x.Bio).HasMaxLength(4000);
        AsJson(b.Property(x => x.Experience));
        AsJson(b.Property(x => x.Education));
        b.HasOne(x => x.Branch).WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.Department).WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.Designation).WithMany().HasForeignKey(x => x.DesignationId).OnDelete(DeleteBehavior.SetNull);
        b.Property(x => x.MonthlySalary).HasPrecision(14, 2);
    }

    /// <summary>Short lists that are only ever read and saved with the person, so they need no table of their own.</summary>
    private static void AsJson<T>(PropertyBuilder<List<T>> p) => p.HasColumnType("jsonb").HasDefaultValueSql("'[]'::jsonb")
        .HasConversion(v => JsonSerializer.Serialize(v, JsonSerializerOptions.Default), v => JsonSerializer.Deserialize<List<T>>(v, JsonSerializerOptions.Default)!,
            new ValueComparer<List<T>>((a, b) => a!.SequenceEqual(b!), v => v.Aggregate(0, (h, x) => HashCode.Combine(h, x)), v => v.ToList()));
}

public class WorkTaskConfig : IEntityTypeConfiguration<WorkTask>
{
    public void Configure(EntityTypeBuilder<WorkTask> b)
    {
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(x => x.Code).IsUnique();
        b.Property(x => x.Details).HasMaxLength(4000);
        b.Property(x => x.RemindMinutesBefore).HasDefaultValue(WorkTask.DefaultReminder).HasSentinel(-1);
        b.HasIndex(x => x.BookingId);
        b.HasIndex(x => new { x.Status, x.DueAt });
        // Task times are resort-local wall-clock times.
        b.Property(x => x.StartAt).HasColumnType("timestamp without time zone");
        b.Property(x => x.DueAt).HasColumnType("timestamp without time zone");
    }
}


public class InventoryItemConfig : IEntityTypeConfiguration<InventoryItem>
{
    public void Configure(EntityTypeBuilder<InventoryItem> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.HasOne(x => x.Unit).WithMany().HasForeignKey(x => x.UnitId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class VendorConfig : IEntityTypeConfiguration<Vendor>
{
    public void Configure(EntityTypeBuilder<Vendor> b) => b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
}

public class ItemStockConfig : IEntityTypeConfiguration<ItemStock>
{
    public void Configure(EntityTypeBuilder<ItemStock> b)
    {
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => new { x.BranchId, x.ItemId }).IsUnique();
        b.HasMany(x => x.Transactions).WithOne().HasForeignKey(t => t.ItemStockId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Transactions).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Property(x => x.QuantityOnHand).HasPrecision(14, 3);
    }
}

public class StockTransactionConfig : IEntityTypeConfiguration<StockTransaction>
{
    public void Configure(EntityTypeBuilder<StockTransaction> b)
    {
        b.Property(x => x.Id).ValueGeneratedNever();
        b.Property(x => x.Quantity).HasPrecision(14, 3);
        b.Ignore(x => x.Total);
        b.HasOne<PurchaseBill>().WithMany().HasForeignKey(x => x.PurchaseBillId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StockHandover>().WithMany().HasForeignKey(x => x.HandoverId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ItemCategoryConfig : IEntityTypeConfiguration<ItemCategory> { public void Configure(EntityTypeBuilder<ItemCategory> b) { b.HasIndex(x => x.Name).IsUnique(); } }

public class PurchaseBillConfig : IEntityTypeConfiguration<PurchaseBill>
{
    public void Configure(EntityTypeBuilder<PurchaseBill> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.BillDate);
        b.Property(x => x.DiscountPercent).HasPrecision(6, 3);
        b.Property(x => x.VatRate).HasPrecision(6, 4);
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Vendor>().WithMany().HasForeignKey(x => x.VendorId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class StockRequestConfig : IEntityTypeConfiguration<StockRequest>
{
    public void Configure(EntityTypeBuilder<StockRequest> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.Status);
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<StaffMember>().WithMany().HasForeignKey(x => x.RequestedByStaffId).OnDelete(DeleteBehavior.SetNull);
        b.HasMany(x => x.Lines).WithOne().HasForeignKey(l => l.StockRequestId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Lines).UsePropertyAccessMode(PropertyAccessMode.Field);
        b.Ignore(x => x.IsOpen);
    }
}

public class StockRequestLineConfig : IEntityTypeConfiguration<StockRequestLine>
{
    public void Configure(EntityTypeBuilder<StockRequestLine> b)
    {
        b.Property(x => x.Quantity).HasPrecision(14, 3);
        b.Property(x => x.QuantityGiven).HasPrecision(14, 3);
        b.Ignore(x => x.Remaining);
        b.HasOne(x => x.Item).WithMany().HasForeignKey(x => x.InventoryItemId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class StockHandoverConfig : IEntityTypeConfiguration<StockHandover>
{
    public void Configure(EntityTypeBuilder<StockHandover> b)
    {
        b.HasIndex(x => x.Code).IsUnique();
        b.HasOne<Branch>().WithMany().HasForeignKey(x => x.BranchId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<StockRequest>().WithMany().HasForeignKey(x => x.StockRequestId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Department>().WithMany().HasForeignKey(x => x.DepartmentId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne<StaffMember>().WithMany().HasForeignKey(x => x.ReceivedByStaffId).OnDelete(DeleteBehavior.SetNull);
    }
}

public class ContentBlockConfig : IEntityTypeConfiguration<ContentBlock>
{
    public void Configure(EntityTypeBuilder<ContentBlock> b)
    {
        b.HasIndex(x => new { x.Page, x.Key }).IsUnique();
        b.Property(x => x.Section).HasMaxLength(80);
        b.Property(x => x.Body).HasMaxLength(8000);
        b.Property(x => x.LinkText).HasMaxLength(100);
        b.Property(x => x.LinkUrl).HasMaxLength(500);
    }
}

public class TestimonialConfig : IEntityTypeConfiguration<Testimonial> { public void Configure(EntityTypeBuilder<Testimonial> b) { b.Property(x => x.Quote).HasMaxLength(Testimonial.MaxLength); b.Property(x => x.CustomerUserId).HasMaxLength(450); b.HasIndex(x => x.CustomerUserId); } }
public class SubscriberConfig : IEntityTypeConfiguration<NewsletterSubscriber> { public void Configure(EntityTypeBuilder<NewsletterSubscriber> b) { b.HasIndex(x => x.Email).IsUnique(); } }
public class InquiryConfig : IEntityTypeConfiguration<Inquiry> { public void Configure(EntityTypeBuilder<Inquiry> b) { b.Property(x => x.Message).HasMaxLength(4000); b.Property(x => x.ResponseNote).HasMaxLength(2000); b.HasIndex(x => x.IsResolved); } }

public class ConversationConfig : IEntityTypeConfiguration<GodValley.Domain.Messaging.Conversation>
{
    public void Configure(EntityTypeBuilder<GodValley.Domain.Messaging.Conversation> b)
    {
        b.HasIndex(x => x.CustomerUserId).IsUnique();
        b.HasIndex(x => x.LastMessageAtUtc);
    }
}

public class ChatMessageConfig : IEntityTypeConfiguration<GodValley.Domain.Messaging.ChatMessage>
{
    public void Configure(EntityTypeBuilder<GodValley.Domain.Messaging.ChatMessage> b)
    {
        b.Property(x => x.Text).HasMaxLength(4300);
        b.HasIndex(x => new { x.ConversationId, x.SentAtUtc });
        // An inquiry is brought into the chat once, also when two people do it at the same moment.
        b.HasIndex(x => x.InquiryId).IsUnique();
        // The history has to stay, so neither the chat nor the inquiry can be deleted from under it.
        b.HasOne<GodValley.Domain.Messaging.Conversation>().WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Inquiry>().WithMany().HasForeignKey(x => x.InquiryId).OnDelete(DeleteBehavior.Restrict);
        b.HasMany(x => x.Attachments).WithOne().HasForeignKey(a => a.MessageId).OnDelete(DeleteBehavior.Cascade);
        b.Navigation(x => x.Attachments).UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

public class ResortProfileConfig : IEntityTypeConfiguration<ResortProfile>
{
    public void Configure(EntityTypeBuilder<ResortProfile> b)
    {
        b.Ignore(x => x.TaxPolicy);
        b.Property(x => x.MapEmbedUrl).HasMaxLength(1000);
        b.Property(x => x.ServiceChargeRate).HasPrecision(6, 4);
        b.Property(x => x.VatRate).HasPrecision(6, 4);
    }
}

public class CancellationReasonConfig : IEntityTypeConfiguration<CancellationReason>
{
    public void Configure(EntityTypeBuilder<CancellationReason> b) { b.HasIndex(x => x.Code).IsUnique(); }
}

public class ActivityLogEntryConfig : IEntityTypeConfiguration<GodValley.Domain.Audit.ActivityLogEntry>
{
    public void Configure(EntityTypeBuilder<GodValley.Domain.Audit.ActivityLogEntry> b)
    {
        b.ToTable("ActivityLog");
        b.Property(x => x.Details).HasMaxLength(4000);
        b.HasIndex(x => new { x.BranchId, x.AtUtc });
        b.HasIndex(x => x.AtUtc);
        b.HasIndex(x => x.SubjectId);
        b.HasIndex(x => x.ParentId);
    }
}

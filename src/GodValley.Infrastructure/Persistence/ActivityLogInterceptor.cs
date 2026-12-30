using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using GodValley.Application.Abstractions;
using GodValley.Domain.Audit;
using GodValley.Domain.Billing;
using GodValley.Domain.Common;
using GodValley.Domain.Inventory;
using GodValley.Domain.Messaging;
using GodValley.Domain.Notifications;
using GodValley.Domain.Packages;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Staff;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GodValley.Infrastructure.Persistence;

/// <summary>
/// Writes an <see cref="ActivityLogEntry"/> for every domain record that is created, changed or deleted, with the
/// signed-in user who did it. Runs inside the same save, so a change and its log entry are stored together.
/// </summary>
public sealed partial class ActivityLogInterceptor(ICurrentUser? currentUser) : SaveChangesInterceptor
{
    // Bookkeeping fields that change on every save and say nothing about what the user did.
    private static readonly HashSet<string> Ignored = ["CreatedAtUtc", "UpdatedAtUtc", "Id",
        // Who served or added a dish is the user of the entry itself.
        "PlacedByUserId", "AddedByName", "ServedByUserId", "ServedByName", "ServedAtUtc", "TicketedAtUtc", "InvoiceId", "AssignedByUserId",
        "RecordedByUserId", "HandedOverByUserId", "RequestedByUserId",
        "ReminderSentAtUtc", "OverdueNotifiedAtUtc", "DecidedAtUtc",
        // Logged as the customer code, which people can read.
        "CustomerUserId"];
    // Properties that name a record, in order of preference.
    private static readonly string[] ReferenceProperties =
        ["InvoiceNumber", "Code", "RoomNumber", "Title", "Particular", "Description", "Name", "FullName", "UserName", "Reason", "Key", "LotNumber", "AuthorName"];
    // Foreign keys that point at the owning record, so a child's history shows with its parent.
    private static readonly string[] ParentKeys =
        ["InvoiceId", "BookingId", "FoodOrderId", "BookingRoomId", "RoomId", "PackageId", "ItemId", "PurchaseBillId", "HandoverId", "StockRequestId"];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is not null) AddEntries(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is not null) AddEntries(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void AddEntries(DbContext context)
    {
        var now = DateTime.UtcNow;
        var userName = currentUser?.DisplayName ?? currentUser?.UserName ?? "System";
        var entries = context.ChangeTracker.Entries<Entity>()
            // Chats are private and keep their own history: who wrote what and when.
            .Where(e => e.Entity is not (ActivityLogEntry or StaffNotification or Conversation or ChatMessage or ChatAttachment) && e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted)
            .Where(e => !IsSideEffect(e))
            .ToList();

        foreach (var entry in entries)
        {
            var action = entry.State switch
            {
                EntityState.Added => ActivityAction.Created,
                EntityState.Deleted => ActivityAction.Deleted,
                _ => ActivityAction.Updated,
            };
            var details = action == ActivityAction.Updated ? Changes(entry) : Summary(entry);
            if (action == ActivityAction.Updated && details is null) continue; // only timestamps changed
            context.Add(new ActivityLogEntry(now, currentUser?.UserId, userName, action, Friendly(entry.Metadata.ClrType.Name),
                entry.Entity.Id, Reference(entry), details, Parent(entry), Branch(context, entry)));
        }
    }

    /// <summary>
    /// Settling a bill also writes the invoice's lines and closes every dish, and voiding it opens the dishes again. Those follow from the payment or the voiding, which is logged
    /// itself; listing them would put the cashier's name on dishes that others took, cooked and served.
    /// </summary>
    private static bool IsSideEffect(EntityEntry<Entity> e) => e.Entity switch
    {
        InvoiceLine => e.State == EntityState.Added,
        FoodOrderItem i => e.State == EntityState.Modified
                           && (i.Status == FoodItemStatus.Completed || e.OriginalValues.GetValue<FoodItemStatus>(nameof(i.Status)) == FoodItemStatus.Completed),
        _ => false,
    };

    private static string? Changes(EntityEntry<Entity> entry)
    {
        var sb = new StringBuilder();
        // Taking one line out of a package renumbers the others, which nobody asked for.
        foreach (var p in entry.Properties.Where(p => p.IsModified && !Ignored.Contains(p.Metadata.Name) && !p.Metadata.IsShadowProperty()
                                                      && !(entry.Entity is PackageLine && p.Metadata.Name == nameof(PackageLine.DisplayOrder))))
        {
            if (p.Metadata.Name is nameof(StaffRole.Permissions) or nameof(StaffMember.ExtraPermissions) or nameof(StaffMember.RevokedPermissions))
            {
                if (AccessChange(p.OriginalValue as IEnumerable<string> ?? [], p.CurrentValue as IEnumerable<string> ?? [],
                        p.Metadata.Name == nameof(StaffMember.RevokedPermissions)) is not { } change) continue;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(Friendly(p.Metadata.Name)).Append(": ").Append(change);
                continue;
            }
            var before = Show(p.OriginalValue);
            var after = Show(p.CurrentValue);
            if (before == after) continue;
            if (sb.Length > 0) sb.Append("; ");
            sb.Append(Friendly(p.Metadata.Name)).Append(": ").Append(before).Append(" → ").Append(after);
        }
        // Owned values (such as a guest's contact details) are tracked as their own entries.
        foreach (var owned in entry.References.Where(r => r.TargetEntry is { State: EntityState.Modified } && r.Metadata.TargetEntityType.IsOwned()))
            foreach (var p in owned.TargetEntry!.Properties.Where(p => p.IsModified && !p.Metadata.IsShadowProperty()))
            {
                var (before, after) = (Show(p.OriginalValue), Show(p.CurrentValue));
                if (before == after) continue;
                if (sb.Length > 0) sb.Append("; ");
                sb.Append(Friendly(p.Metadata.Name)).Append(": ").Append(before).Append(" → ").Append(after);
            }
        return sb.Length == 0 ? null : sb.ToString();
    }

    /// <summary>Who may do what is spelled out in full: which features were given and which were taken away.</summary>
    private static string? AccessChange(IEnumerable<string> before, IEnumerable<string> after, bool revoked)
    {
        static string Labels(IEnumerable<string> keys) => string.Join(", ", keys.Select(k => Permissions.All.FirstOrDefault(p => p.Key == k)?.Label ?? k));
        var (old, now) = (before.ToHashSet(), after.ToHashSet());
        var (given, taken) = (now.Except(old).ToList(), old.Except(now).ToList());
        if (given.Count == 0 && taken.Count == 0) return null;
        return string.Join("; ", new[] { given.Count > 0 ? (revoked ? "revoked " : "given ") + Labels(given) : null, taken.Count > 0 ? (revoked ? "restored " : "removed ") + Labels(taken) : null }.OfType<string>());
    }

    /// <summary>A few headline values for a created or deleted record (status, amounts, quantities).</summary>
    private static string? Summary(EntityEntry<Entity> entry)
    {
        string[] keys = ["Status", "TicketCode", "GrandTotal", "AmountDue", "Amount", "Quantity", "Rate", "Price", "Method", "Reason", "VoidReason",
            "SupplierBillNumber", "DepartmentName", "ReceivedByName"];
        var parts = entry.Properties.Where(p => keys.Contains(p.Metadata.Name) && p.CurrentValue is not null)
            .Select(p => $"{Friendly(p.Metadata.Name)}: {Show(p.CurrentValue)}").ToList();
        return parts.Count == 0 ? null : string.Join("; ", parts);
    }

    private static string? Reference(EntityEntry<Entity> entry)
    {
        if (entry.Entity is ItemStock { Item: { } item }) return item.Code;
        foreach (var name in ReferenceProperties)
        {
            var p = entry.Properties.FirstOrDefault(x => x.Metadata.Name == name);
            if (p?.CurrentValue is string s && !string.IsNullOrWhiteSpace(s)) return s;
        }
        return null;
    }

    private static Guid? Parent(EntityEntry<Entity> entry)
    {
        foreach (var name in ParentKeys)
        {
            var p = entry.Properties.FirstOrDefault(x => x.Metadata.Name == name && x.Metadata.IsForeignKey());
            if (p?.CurrentValue is Guid g && g != Guid.Empty) return g;
        }
        return null;
    }

    /// <summary>The branch of the record or of what it is part of; for anything shared by the resort, the branch of the user.</summary>
    private Guid? Branch(DbContext context, EntityEntry<Entity> entry)
    {
        for (EntityEntry? e = entry; e is not null; e = Owner(context, e))
            if (e.Entity is IBranchOwned owned) return owned.BranchId;
        return currentUser is { IsBranchLimited: true } ? currentUser.BranchId : null;
    }

    private static EntityEntry? Owner(DbContext context, EntityEntry entry)
    {
        foreach (var key in entry.Metadata.GetForeignKeys().Where(k => k.DeleteBehavior == DeleteBehavior.Cascade && k.Properties.Count == 1))
            if (entry.Property(key.Properties[0].Name).CurrentValue is Guid id
                && context.ChangeTracker.Entries<Entity>().FirstOrDefault(x => x.Entity.Id == id) is { } owner) return owner;
        return null;
    }

    private static string Show(object? value) => value switch
    {
        null => "(empty)",
        string s when s.Length == 0 => "(empty)",
        string s => s.Length > 120 ? s[..119] + "…" : s,
        decimal d => d.ToString("#,##0.##", CultureInfo.InvariantCulture),
        DateTime dt => dt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " UTC",
        DateOnly d => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        Enum e => Friendly(e.ToString()),
        System.Collections.IEnumerable list and not string => string.Join(", ", list.Cast<object>().Take(10)),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? "",
    };

    /// <summary>"FoodOrderItem" → "Food order item".</summary>
    private static string Friendly(string name)
    {
        var words = Words().Replace(name, " $1").Trim();
        return words.Length == 0 ? name : char.ToUpperInvariant(words[0]) + words[1..].ToLowerInvariant();
    }

    [GeneratedRegex("(?<!^)([A-Z])")]
    private static partial Regex Words();
}

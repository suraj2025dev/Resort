using GodValley.Application.Abstractions;
using GodValley.Domain.Cms;
using GodValley.Domain.Messaging;
using GodValley.Domain.Notifications;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Tasks;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace GodValley.Infrastructure.Services;

/// <summary>In-process signal to the open screens. The site runs as one instance; screens also refresh on a timer.</summary>
public class LiveUpdates(ILogger<LiveUpdates> logger) : ILiveUpdates
{
    public event Action<string>? Changed;

    public void Publish(string topic)
    {
        // One failing screen must not stop the others, or the operation that caused the update.
        foreach (var handler in Changed?.GetInvocationList().Cast<Action<string>>() ?? [])
        {
            try { handler(topic); }
            catch (Exception ex) { logger.LogDebug(ex, "A screen could not be updated"); }
        }
    }
}

/// <summary>After a save, signals the users who got a notification, the order boards, the to-do lists, the inquiries and the chats if their records changed.</summary>
public sealed class LiveUpdateInterceptor(ILiveUpdates live) : SaveChangesInterceptor
{
    private readonly HashSet<string> topics = [];

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        topics.Clear();
        foreach (var e in eventData.Context?.ChangeTracker.Entries().Where(e => e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted) ?? [])
        {
            if (e.Entity is StaffNotification n) topics.Add(ILiveUpdates.User(n.UserId));
            else if (e.Entity is FoodOrder or FoodOrderItem) topics.Add(ILiveUpdates.Orders);
            else if (e.Entity is WorkTask) topics.Add(ILiveUpdates.Tasks);
            else if (e.Entity is Inquiry) topics.Add(ILiveUpdates.Inquiries);
            else if (e.Entity is Conversation c) topics.UnionWith([ILiveUpdates.Chats, ILiveUpdates.Chat(c.CustomerUserId)]);
        }
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        foreach (var t in topics) live.Publish(t);
        topics.Clear();
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }
}

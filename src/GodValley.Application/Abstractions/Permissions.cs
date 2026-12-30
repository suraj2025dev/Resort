namespace GodValley.Application.Abstractions;

/// <summary>One feature that can be switched on for a role. Granting it also grants what it <paramref name="Requires"/>.</summary>
public sealed record PermissionInfo(string Key, string Label, string Help, string? Requires = null);

public sealed record PermissionGroup(string Title, IReadOnlyList<PermissionInfo> Items);

/// <summary>
/// The features a staff role can be given. Pages use the keys as authorization policies, services check them through
/// <see cref="ICurrentUser.Can"/>, and Settings &gt; Roles lists them as tick boxes.
/// </summary>
public static class Permissions
{
    /// <summary>Policy for the admin panel itself: any staff role.</summary>
    public const string Backoffice = "backoffice";

    public const string BookingsView = "bookings.view";
    public const string BookingsManage = "bookings.manage";
    public const string TablesManage = "tables.manage";
    public const string RoomsView = "rooms.view";
    public const string RoomsStatus = "rooms.status";
    public const string RoomsManage = "rooms.manage";
    public const string OrdersView = "orders.view";
    public const string OrdersCreate = "orders.create";
    public const string OrdersServe = "orders.serve";
    public const string OrdersOverride = "orders.override";
    public const string TicketsKitchen = "tickets.kitchen";
    public const string TicketsBar = "tickets.bar";
    public const string BillingTake = "billing.take";
    public const string InvoicesView = "invoices.view";
    public const string InvoicesVoid = "invoices.void";
    public const string FinanceView = "finance.view";
    public const string ActivityView = "activity.view";
    public const string CustomersManage = "customers.manage";
    public const string MessagesReply = "messages.reply";
    public const string StaffView = "staff.view";
    public const string StaffManage = "staff.manage";
    public const string RolesManage = "roles.manage";
    public const string TasksManage = "tasks.manage";
    public const string CalendarView = "calendar.view";
    public const string InventoryRequest = "inventory.request";
    public const string InventoryManage = "inventory.manage";
    public const string SettingsManage = "settings.manage";
    public const string CmsManage = "cms.manage";

    public static readonly IReadOnlyList<PermissionGroup> Groups =
    [
        new("Reservations",
        [
            new(BookingsView, "See hotel bookings", "Booking list and booking details"),
            new(BookingsManage, "Manage hotel bookings", "Create, confirm, check in, check out, cancel, record advances", BookingsView),
            new(TablesManage, "Restaurant table reservations", "See, create, confirm and cancel table reservations"),
        ]),
        new("Rooms",
        [
            new(RoomsView, "See rooms", "Room list with who is staying"),
            new(RoomsStatus, "Change room status", "Housekeeping: Ready, Cleaning, Maintenance, Out of order", RoomsView),
            new(RoomsManage, "Add and edit rooms", "Room price, occupancy, description, amenities and photos", RoomsView),
        ]),
        new("Restaurant",
        [
            new(OrdersView, "See food orders", "Current orders, order lists and order details"),
            new(OrdersCreate, "Take food orders", "New table and room-service orders, add items, charge to room", OrdersView),
            new(OrdersServe, "Mark dishes served", "For kitchen staff and waiters; the user is recorded on each dish", OrdersView),
            new(OrdersOverride, "Override cooking and served status", "For managers: put a dish back to cooking, cancel dishes and orders", OrdersView),
            new(TicketsKitchen, "Kitchen tickets (KOT)", "See kitchen tickets and be notified of new ones", OrdersView),
            new(TicketsBar, "Bar tickets (BOT)", "See bar tickets and be notified of new ones", OrdersView),
        ]),
        new("Billing and finance",
        [
            new(BillingTake, "Bill guests and take payments", "Prepare bills, take payments, issue invoices", InvoicesView),
            new(InvoicesView, "See invoices", "Invoice list, details and printing"),
            new(InvoicesVoid, "Void invoices", "Cancel an issued invoice", InvoicesView),
            new(FinanceView, "See revenue", "Revenue reports and this month's revenue on the dashboard"),
            new(ActivityView, "See the activity log", "Who did what, on every record"),
            new(CustomersManage, "Customer accounts", "See website customers and block or unblock them"),
        ]),
        new("Customer service",
        [
            new(MessagesReply, "Customer messages and inquiries", "Chat with customers, and see, answer and resolve inquiries. Without this, neither shows on the home page"),
        ]),
        new("Staff and tasks",
        [
            new(StaffView, "See staff", "Staff list and details"),
            new(StaffManage, "Create and edit staff", "Staff records, logins, passwords and role assignment", StaffView),
            new(RolesManage, "Create roles and set access", "This page"),
            new(TasksManage, "Assign tasks", "See everyone's tasks; create, assign, edit and delete them. Without this, staff see only their own tasks"),
            new(CalendarView, "Calendar", "Tasks, events and arrivals by date"),
        ]),
        new("Stock and setup",
        [
            new(InventoryRequest, "Request items", "Ask the inventory manager for stock items for the own department"),
            new(InventoryManage, "Inventory", "Stock items, purchase bills, handing items over to departments, and vendors", InventoryRequest),
            new(SettingsManage, "Settings", "Room types, packages, services, menu, tables, employees setup and resort details"),
            new(CmsManage, "Website content", "Website pages, gallery, reviews and newsletter"),
        ]),
    ];

    public static readonly IReadOnlyList<PermissionInfo> All = Groups.SelectMany(g => g.Items).ToList();

    /// <summary>The keys together with everything that needs one of them: without seeing bookings, nobody can manage them.</summary>
    public static IReadOnlyList<string> WithDependents(IEnumerable<string> keys)
    {
        var set = keys.ToHashSet();
        return All.Where(p => Normalize([p.Key]).Any(set.Contains)).Select(p => p.Key).ToList();
    }

    /// <summary>Keeps only known keys and adds what each one requires (managing bookings needs seeing them).</summary>
    public static IReadOnlyList<string> Normalize(IEnumerable<string> keys)
    {
        var known = All.ToDictionary(p => p.Key);
        var result = new HashSet<string>();
        foreach (var key in keys)
            for (var k = key; k is not null && known.TryGetValue(k, out var info) && result.Add(k); k = info.Requires) { }
        return All.Where(p => result.Contains(p.Key)).Select(p => p.Key).ToList();
    }
}

/// <summary>Built-in roles. The administrator can add more under Settings &gt; Roles.</summary>
public static class Roles
{
    /// <summary>Always has every permission and can't be edited, so the resort can't lock itself out.</summary>
    public const string Admin = "Admin";
    public const string Manager = "Manager";
    public const string Staff = "Staff";
    public const string Waiter = "Waiter";
    public const string Cashier = "Cashier";
    public const string Kitchen = "Kitchen";
    /// <summary>Website account; never a staff role.</summary>
    public const string Customer = "Customer";

    /// <summary>The access each built-in role starts with. Changes made by the administrator are kept.</summary>
    public static readonly IReadOnlyList<(string Name, string Description, IReadOnlyList<string> Permissions)> BuiltIn =
    [
        (Admin, "Administrator: full access to everything, at every branch", Permissions.All.Select(p => p.Key).ToList()),
        (Manager, "Runs the resort day to day: everything except creating roles",
            Permissions.All.Select(p => p.Key).Where(k => k != Permissions.RolesManage).ToList()),
        (Staff, "Front office: reservations, rooms, restaurant and billing",
        [
            Permissions.BookingsView, Permissions.BookingsManage, Permissions.TablesManage, Permissions.RoomsView, Permissions.RoomsStatus,
            Permissions.RoomsManage, Permissions.OrdersView, Permissions.OrdersCreate, Permissions.BillingTake, Permissions.InvoicesView,
            Permissions.StaffView, Permissions.TasksManage, Permissions.CalendarView,
            Permissions.InventoryRequest, Permissions.InventoryManage,
        ]),
        (Waiter, "Restaurant and room-service orders, serving, table reservations",
            [Permissions.OrdersView, Permissions.OrdersCreate, Permissions.OrdersServe, Permissions.TablesManage, Permissions.InventoryRequest]),
        (Cashier, "Billing, payments and invoices",
            [Permissions.BillingTake, Permissions.InvoicesView, Permissions.OrdersView, Permissions.OrdersCreate, Permissions.InventoryRequest]),
        (Kitchen, "Kitchen and bar: tickets (KOT/BOT), marking dishes served, stock",
            [Permissions.OrdersView, Permissions.OrdersServe, Permissions.TicketsKitchen, Permissions.TicketsBar,
                Permissions.InventoryRequest, Permissions.InventoryManage]),
    ];
}

/// <summary>
/// What each staff role may do, and what single staff members may do on top of their role or were barred from. Held in memory and refreshed when
/// either is saved, so changes apply immediately.
/// </summary>
public interface IRoleAccess
{
    /// <summary>Names of all staff roles, Admin included.</summary>
    IReadOnlyCollection<string> StaffRoles { get; }
    IReadOnlyCollection<string> PermissionsOf(string role);
    /// <summary>True when any of the roles has the permission. <see cref="Permissions.Backoffice"/> means any staff role.</summary>
    bool Allows(IEnumerable<string> roles, string permission);
    /// <summary>
    /// The same for one login, counting its extra permissions, which only work together with a staff role, and its revoked ones,
    /// which win over both. Nothing can be revoked from Admin.
    /// </summary>
    bool Allows(string? userId, IEnumerable<string> roles, string permission);
    /// <summary>Logins that were given the permission personally.</summary>
    IReadOnlyCollection<string> UsersWithExtra(string permission);
    /// <summary>Logins the permission was taken away from personally.</summary>
    IReadOnlyCollection<string> UsersWithRevoked(string permission);
    Task ReloadAsync(CancellationToken ct = default);
}

/// <summary>Tells open screens that something changed, so notification panels and order boards refresh without polling.</summary>
public interface ILiveUpdates
{
    /// <summary>Topic for food orders and their tickets.</summary>
    const string Orders = "orders";
    /// <summary>Topic for staff tasks.</summary>
    const string Tasks = "tasks";
    /// <summary>Topic for inquiries from the website.</summary>
    const string Inquiries = "inquiries";
    /// <summary>Topic for all chats with customers, for staff.</summary>
    const string Chats = "chats";
    /// <summary>Topic for the chat of one customer.</summary>
    static string Chat(string customerUserId) => "chat:" + customerUserId;
    /// <summary>Topic for one user's notifications.</summary>
    static string User(string userId) => "user:" + userId;

    event Action<string>? Changed;
    void Publish(string topic);
}

# God Valley Resort & Restaurant

Website and back-office system for God Valley Resort & Restaurant, built from the Figma designs.

- **Public website:** home, rooms, packages, restaurant and menu, gallery, about, contact, online room booking (pay at the resort), table reservations, customer sign-up and customer dashboard.
- **Admin system:** dashboard, hotel and package reservations, restaurant reservations, restaurant and room-service orders, rooms, billing with printable tax invoices, revenue, customers, staff, calendar, tasks, inventory, settings and website CMS.

## Tech stack

| Layer | Project | What it holds |
|---|---|---|
| Domain | `src/GodValley.Domain` | Aggregates, value objects and business rules (DDD). No framework dependencies. |
| Application | `src/GodValley.Application` | Use-case services, DTOs and interfaces (clean architecture). |
| Infrastructure | `src/GodValley.Infrastructure` | EF Core + PostgreSQL, ASP.NET Core Identity, email, file storage, seeding. |
| Web | `src/GodValley.Web` | Blazor Web App (interactive server) for both the website and the admin. |
| Tests | `tests/*` | xUnit tests for domain rules and helpers. |

.NET 10, EF Core 10, Npgsql 10, Bootstrap 5, Bootstrap Icons. No CDN is used; all fonts, icons and images are served from `wwwroot`.

## Run it on a Mac

1. Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and PostgreSQL 16 or later (for example [Postgres.app](https://postgresapp.com) or `brew install postgresql@16`).
2. Set the database connection. The default in `src/GodValley.Web/appsettings.json` is
   `Host=localhost;Port=5432;Database=godvalley;Username=postgres;Password=postgres`.
   Change it there, or keep secrets out of the file with:
   ```bash
   cd src/GodValley.Web
   dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Host=localhost;Database=godvalley;Username=YOUR_USER;Password=YOUR_PASSWORD"
   ```
3. Run:
   ```bash
   cd src/GodValley.Web
   dotnet run
   ```
   On first start the app creates the database, applies migrations and seeds demo content (rooms, packages, menu, tables, CMS text, gallery).
4. Open http://localhost:5063 (or run `dotnet run --launch-profile https` for https://localhost:7243).
   - Website: `/`
   - Admin: `/admin`, sign in at `/Account/Login`.

### Admin login

In Development the first admin is created as **admin / Admin@12345** (from `appsettings.Development.json`). Change the password from *Profile* after the first sign-in.

In Production nothing is created until you set `Seed:AdminPassword` (environment variable `Seed__AdminPassword`). Set it for the first start, sign in, then remove it.

## Configuration

| Setting | Purpose |
|---|---|
| `ConnectionStrings:DefaultConnection` | PostgreSQL connection string. |
| `Seed:AdminUserName`, `Seed:AdminEmail`, `Seed:AdminPassword` | First administrator account. |
| `Seed:DemoData` | `true` (default) fills empty tables with sample rooms, packages, menu, lookups and website text on start. Set `false` on the live site so it starts empty and deleted data doesn't come back. |
| `Smtp:*` | Mail server for booking confirmations and password resets. While `Smtp:Host` is empty, emails are written to the log instead of being sent. |
| `Site:BaseUrl` | Public address of the website, for example `https://godvalley.com.np`. Used for the "View or manage your booking" link in confirmation emails. |
| `Storage:UploadsPath` | Folder for uploaded pictures. Defaults to `wwwroot/uploads`; set it in production to a folder outside the app so redeploys keep the pictures. |
| `DataProtection:KeysPath` | Folder for the keys that sign login cookies and booking links. Set it in production so these survive restarts and redeploys. |

Resort name, address, phones, PAN/VAT number, service charge, VAT and opening hours are edited in the admin under **Settings > General**.

Uploaded pictures are stored in `src/GodValley.Web/wwwroot/uploads` unless `Storage:UploadsPath` is set. Back this folder up together with the database.

## Deploying

```bash
dotnet publish src/GodValley.Web -c Release -o ./publish
```
Run `publish/GodValley.Web` (or `dotnet GodValley.Web.dll`) behind Nginx, IIS or Azure App Service with `ASPNETCORE_ENVIRONMENT=Production`, the connection string and the SMTP settings as environment variables. Blazor Server needs WebSockets enabled on the proxy. Migrations run automatically on start.

For the VPS (Docker on `shared-network` with `shared-postgres`) there is a one-click GitHub Action: see [deploy/README.md](deploy/README.md).

## Database migrations

Migrations live in `src/GodValley.Infrastructure/Persistence/Migrations`. After changing the model:
```bash
dotnet tool install --global dotnet-ef
dotnet ef migrations add <Name> -p src/GodValley.Infrastructure -s src/GodValley.Web -o Persistence/Migrations
```

## Tests

```bash
dotnet test GodValleyResort.slnx
```

## Roles

| Role | Access |
|---|---|
| Admin | Everything, including settings, staff creation, website CMS, finance, the activity log and voiding invoices. |
| Staff | Front office: reservations, rooms, restaurant, billing, inventory, calendar and tasks. |
| Waiter | Restaurant and room-service orders, current orders and table reservations. |
| Cashier | Billing, payments and invoices, plus restaurant orders. |
| Kitchen | Current orders, kitchen and bar tickets (KOT/BOT), marking dishes served, inventory. |
| Customer | Website account: own bookings, table reservations and profile. |

Staff logins are created from **Staffs > Create Staff** (or later from the staff member's edit page) by ticking *Create a login* and choosing a role. The role of an existing login is changed on the same page.

## Business rules worth knowing

- Prices: subtotal, minus discount, plus 10% service charge, then 13% VAT on the amount plus service charge (rates are editable).
- Package price is per guest and is added on top of the rooms booked with it.
- Online bookings start as *Pending* and are paid at the resort. Front-desk bookings start as *Confirmed*.
- A guest can only be checked out after the final bill is paid. Room-service orders charged to the room are added to that bill.
- Room numbers are allocated automatically when a booking is placed, with a database lock so two people can't book the same last room.
- Guests see their booking at **My Booking** (`/my-booking`) with the booking number and email, or straight from the signed link in the confirmation email. They can cancel there before the check-in day. Signed-in customers can add a looked-up booking to their account; bookings are never attached to an account by email alone, because sign-up doesn't verify the email address.
- Room service can only be ordered for checked-in guests.
- A package's nights are the minimum stay; guests can stay longer.
- Rooms: a **room type** (Rooms > Room types) holds the rate, occupancy, description, amenities and photos; each physical **room** (room number) belongs to one type. At check-out the rooms go to *Cleaning*; housekeeping sets them back to *Ready*. Rooms awaiting cleaning can still be booked for later dates.
- Check-in records how many adults and children actually arrived. After the final bill is paid, the invoice page offers to check the guest out.
- Restaurant items go *Cooking* → *Served* → *Completed* (when the order is paid or charged to the room). Each food category is prepared in the kitchen (KOT) or the bar (BOT); tickets are printed from the order page and only list items not sent before.
- Every create, change and delete is written to the **activity log** (Finance > Activity Log) with the user who did it. Invoice and booking pages show their own history.
- Dates are shown in AD (Gregorian). Times use Nepal time (Asia/Kathmandu).

## Not in this release

- Online card, eSewa and Khalti payments (shown as "coming soon"; bookings are pay-at-resort).
- Bikram Sambat (BS) date display.
- Payroll and attendance for staff.

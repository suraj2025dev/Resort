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
| `Smtp:*` | Mail server for booking confirmations, password resets and the password links of new staff. While `Smtp:Host` is empty, emails are written to the log instead of being sent. |
| `Site:BaseUrl` | Public address of the website, for example `https://godvalley.com.np`. Used for the "View or manage your booking" link in confirmation emails. |
| `Storage:UploadsPath` | Folder for uploaded pictures. Defaults to `wwwroot/uploads`; set it in production to a folder outside the app so redeploys keep the pictures. |
| `Storage:ChatFilesPath` | Private folder for photos and videos sent in customer chats. It must not be inside `wwwroot` or the uploads folder. Defaults to `chat` next to `Storage:UploadsPath`, or `App_Data/chat` when that is not set. |
| `DataProtection:KeysPath` | Folder for the keys that sign login cookies and booking links. Set it in production so these survive restarts and redeploys. |

Resort name, address, phones, PAN/VAT number, service charge, VAT and opening hours are edited in the admin under **Settings > General**.

Uploaded pictures are stored in `src/GodValley.Web/wwwroot/uploads` unless `Storage:UploadsPath` is set. Photos and videos from customer chats are kept apart in `Storage:ChatFilesPath`. Back both folders up together with the database.

## Website effects

`wwwroot/js/site.js` runs the sliding rows, the fading top picture of the home page, the sections that rise into view and the full-screen photo viewer. It works from `data-` attributes, so pages only need the components `Carousel`, `PhotoSlider`, `MasonryGallery` or a `data-viewer` list (see `ViewerPhoto`). Visitors who set their device to reduced motion get the same functions without movement. The pictures the home page fades to are chosen in **Website CMS > Pages > Home > Top picture**, and photo captions under **Gallery & Reviews**.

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
The billing, check-in and staff login tests need PostgreSQL. They create and drop their own databases (`godvalley_test_...`) on `localhost:5432` as `postgres`/`postgres`; set `GODVALLEY_TEST_DB` to a connection string to use another server.

## Roles

Access is set per role under **Settings > Roles & Access**: tick the features a role can use, or create new roles. Changes apply right away. These roles exist from the start:

| Role | Access it starts with |
|---|---|
| Admin | Everything. Can't be edited or deleted. |
| Manager | Everything except creating roles. |
| Staff | Front office: reservations, rooms, taking orders, billing, inventory, calendar and tasks. |
| Waiter | Restaurant and room-service orders, marking dishes served, table reservations, requesting stock items. |
| Cashier | Billing, payments and invoices, plus taking restaurant orders and requesting stock items. |
| Kitchen | Kitchen and bar tickets (KOT/BOT), marking dishes served, inventory. |
| Customer | Website account: own bookings, table reservations and profile. Not a staff role. |

A login is locked when the staff member is set to *Resigned* (open sessions end within 5 minutes) and opened again if they come back.

**Staffs > Create Staff** asks for name, email, contact, role and official details, and creates the login: the person signs in with their email and chooses their password through a link that is emailed to them and works for one day. Without a mail server, make the link on their edit page and send it yourself. Staff fill in the rest and add their picture under **Profile**; their name, email, contact and official details are read-only to them. People can only give roles, and edit roles, whose access is within their own.

### Different access for one person

**Settings > Roles & Access > Access for individual staff** gives a single staff member features their role doesn't include, for example a waiter who may also see revenue, or revokes features the role does include, for example a cashier who may not take orders. The person keeps their role and others with it are not affected.

- Revoking wins over the role, also when the role changes. What needs a revoked feature is revoked with it: without *See hotel bookings* nobody can manage them. Nothing can be revoked from Admin.
- *Back to the role's access* undoes both.
- It needs *Create roles and set access* (only Admin has it at first). Nobody can give access they don't have, or change their own.
- It applies right away, only at the person's own branch, and is written to the activity log. The person is notified.
- It stays when the role changes, and is cleared when the person becomes Admin.
- Nobody can reset the password or change the role of someone whose role or extra access goes beyond their own.

### Branch separation

The role decides *what* someone can do, their branch decides *where*. Every staff member belongs to one branch and only sees and handles its bookings, table reservations, rooms, tables, orders, tickets, bills, revenue, stock, item requests, tasks, staff, activity log and notifications. Only the **Admin** role works across all branches; Admin pages have a branch filter. A changed branch applies right away, and the person's unfinished tasks move along, except tasks for a booking, which stay at the booking's branch and become unassigned.

- Enforced in `AppDbContext`: a query filter on every `IBranchOwned` record, and a check on every save. New records that belong to a branch should implement `IBranchOwned`. Guests on the website and background work are not limited.
- Room types, menu, packages, extra services, taxes, website content, inventory items, customer accounts and roles are shared by the whole resort, so anyone whose role allows it can change them.
- Without an active branch the resort is one location and nobody is limited. The first active branch takes over all existing records and staff.

Features are defined in `src/GodValley.Application/Abstractions/Permissions.cs`. Pages use the keys as authorization policies and the services check them again with `ICurrentUser.Demand`.

## Business rules worth knowing

- Prices: subtotal, minus discount, plus 10% service charge, then 13% VAT on the amount plus service charge (rates are editable).
- **Website pages** follow the Figma designs; their styles are in `wwwroot/site.css`, where `--u` is one pixel of the 1728 px wide design. On laptops and larger screens the design is shown at about 80% of the window width; change the factor in `--u` to make every page larger or smaller. Every section is listed in `SiteCatalog` with the design's standard text and pictures, which the site shows until the section is edited in Website CMS > Pages. There, sections can be edited, hidden or put back, and lists (services, amenities, offers, memories and others) can be added to, reordered and deleted, next to a live preview. *Text size* there sets the size of the text on all public pages. Rooms, packages, dishes, photos, reviews and contact details come from their own admin screens.
- **Packages** are built from rooms, additional services and other items (Settings > Resort / Package > Packages). Every line has the package's own price, charged once, per guest, per night or per guest per night; it starts at the usual price and is not linked to it afterwards. A base price per person can be added on top. The website shows the price per person for the number of guests set on the package.
- Rooms a package includes are paid for by the package price and picked automatically when the package is chosen. Extra rooms are charged at their own rate. A package without rooms is added on top of the rooms booked with it.
- Staff can change a package for one guest, or make one up, while booking (*New Booking*, *Package Reservation*) and later with *Change package* on the booking, until the final bill is paid. The package on sale stays as it is. Rooms can only be swapped before check-in.
- **Registered customers**: everyone who signs up on the website gets a customer code (GVC000001), shown on their dashboard. Staff who take a booking, table reservation or restaurant order, or prepare a bill, can find the account by code, email or contact number and link it. When they type the email or number of a registered customer into a booking or table reservation, the account is offered. A table order starts in the name of the customer who reserved the table and was marked as arrived; staff can remove it. The contact details are filled in, the booking shows in the customer's account, and the bill is in their name. The printed bill shows their name, address, contact number and PAN/VAT number if given, not the code. Customers belong to no branch, so staff of any branch can find them, but the search shows only contact details. Phone numbers are not verified, so staff should confirm the name before linking.
- **Customer history**: *Customer details* in Finance > Customers (`/admin/customers/{id}`) shows a customer's upcoming visits, past stays, restaurant orders, table reservations and transactions, as far as the staff member may see bookings, orders and bills, and only for their own branch. The customer sees the same in their dashboard, with each stay and order itemised, and can open and print their bills. Visits made with the same email or number but without the account are listed for staff, who can add them after checking the name; they are never added by themselves. A bill follows the booking or order it settles.
- Advances are kept with their date and payment method. Advances taken before this was added show as *Date not recorded*.
- **Customer messages**: every registered customer has one chat with the resort, under *Messages* in their dashboard and in the admin. Messages can hold photos (up to 10 MB) and videos (up to 50 MB), at most 5 at a time and 200 MB a day per customer (`ChatLimits`), and are kept for good: nobody can edit or delete them. The files are private and only open for that customer and for staff with *Customer messages and inquiries* (Admin and Manager at first). Chats are shared by all branches, because customers belong to none. Staff get one notification when a customer starts waiting, and the customer gets one email when the first unread answer arrives. Chats are not copied to the activity log.
- **Inquiries** come from the contact and package enquiry forms. Open ones show on the admin home page next to the to-do list. Resolving one needs a remark and how it was answered: on a call, in Messages, by email or in person. When the person was signed in as a customer, *Answer in Messages* brings the inquiry into their chat.
- Online bookings start as *Pending* and are paid at the resort. Front-desk bookings start as *Confirmed*.
- A booking made on the website holds its rooms for 24 hours. If staff have not confirmed it, checked the guest in or taken a payment by then, it is cancelled as *Not confirmed in time*, and staff and the guest are told. Online, a guest can book up to 5 rooms and 30 nights at a time, have 3 bookings waiting to be confirmed (by email, phone number or account), and make 5 bookings a day from one network address. The limits are in `OnlineBookingLimits`; staff have none. The address limit needs the reverse proxy to pass `X-Forwarded-For`, as `deploy/nginx-resort.conf` does.
- A guest can only be checked out after the final bill is paid, also when an advance already covers the stay. Room-service orders charged to the room are added to that bill, and once it is paid nothing more can be ordered to the room.
- The final bill uses the service charge and VAT rates the booking was made with, not rates changed since.
- Voiding a stay's final invoice opens the bill again: only the advance counts as paid, and the room-service orders are back on the room. Voiding a restaurant invoice opens its order again, to be corrected and billed again or cancelled. New guests at the table get an order of their own.
- A room stays taken while its guest is checked in, also after the check-out date, and nobody else can be checked in to it.
- **Guest reviews**: only signed-in customers can write one, with *Review us* at the bottom right of every website page. Staff can't add or edit reviews. A new review stays off the website until someone with *Website content* shows it under Website CMS > Gallery & Reviews; they are notified of each one. A customer can send the next review once the last one was shown or hidden.
- **To-do list**: the admin home page starts with the signed-in person's open tasks, customer service first and then by deadline. People who can assign tasks also see unassigned ones, which they can take, and can switch to everyone's. The assignee is notified before the deadline (1 hour unless the task says otherwise) and again when it passes; for tasks without a login behind them, whoever gave the task or can assign it is told instead.
- New tasks and events start today or later and end after the current time. A late task can still be edited and completed; its dates can only be moved to the present or future.
- An extra service with *Add to the staff to-do list when booked* (such as airport transport) creates an unassigned customer service task for each booking that has it, also through a package. It is removed when the booking is cancelled or the service is taken off.
- **Branches** (Settings > Employees > Branches): each has its own address, phones, emails and map. The map is found from the address unless a place, Google Maps link or embed code is given, and can be turned off. Every room and table belongs to one. With two or more branches on the website, the contact page shows a section for each, and guests choose a location before booking a room or reserving a table. A booking is for one location. Branches without bookable rooms or tables are not offered there, and *Show on website* hides one completely. The menu, packages, extra services, taxes and opening hours are shared by all branches.
- Room numbers are allocated automatically when a booking is placed, with a database lock so two people can't book the same last room.
- Guests see their booking at **My Booking** (`/my-booking`) with the booking number and email, or straight from the signed link in the confirmation email. They can cancel there before the check-in day. Signed-in customers can add a looked-up booking to their account; bookings are never attached to an account by email alone, because sign-up doesn't verify the email address.
- After a successful save, admin pages go back to their list with the message on top (`AttemptThenOpen` and `GoTo` in `AppComponentBase`). Steps with more to do on the same page stay there: serving dishes, linking a customer, the paid invoice (to print or check out), website content and general settings.
- Room service can only be ordered for checked-in guests.
- A package's nights are the minimum stay; guests can stay longer.
- Rooms: a **room type** (Settings > Resort / Package > Room types) is only a name and a code. Price, occupancy, description, amenities and photos are entered on each **room** when it is added. The website groups rooms of one type that share price and occupancy into one card. At check-out the rooms go to *Cleaning*; housekeeping sets them back to *Ready*. Rooms awaiting cleaning can still be booked for later dates.
- **Reserved rooms and tables**: a booking that waits for confirmation shows its room or table as *On hold*; confirming it makes that *Reserved*, in the admin and on the website, for its nights or its two-hour table time only. Both can't be booked by anyone else meanwhile, and cancelling frees them. Staff see it on **Rooms**, on the day's table board under **Reservation > Restaurant Reservation List** and when booking; guests on the rooms page, in the calendar of each room, while booking a room and when choosing a table. Guests never see who reserved it. A guest who arrived keeps the table for the rest of the two hours. The guest is emailed when a table is confirmed.
- Check-in records how many adults and children actually arrived. After the final bill is paid, the invoice page offers to check the guest out.
- Restaurant items go *Cooking* → *Served* → *Completed* (when the order is paid or charged to the room). Placing an order, or adding dishes to it, sends a KOT to the kitchen and a BOT to the bar automatically (by food category). They show on **Restaurant > Kitchen & Bar Tickets**, which can also print each new ticket.
- Only roles with *Mark dishes served* (kitchen and waiters) can mark dishes served, and each dish keeps who served it. Putting a dish back to cooking and cancelling dishes or orders needs *Override cooking and served status* (Admin, Manager). An order can't be paid or charged to the room while a dish is still cooking.
- Staff get **notifications** (the bell in the admin panel) for tasks assigned to them, item requests, new tickets, served or cancelled orders, new bookings and table reservations, rooms to clean and changes to their login, depending on their role.
- Every create, change and delete is written to the **activity log** (Finance > Activity Log) with the user who did it. It can be searched and filtered by branch, staff member, department, record, action and date; the department is the one the person is in now. Invoice, order and booking pages show the whole history from the first dish or booking to the payment.
- **Inventory**: items (Inventory > Items) are headings with a code, category and unit, shared by all branches. Stock, purchases, usage and requests belong to a branch; an item shows in a branch's stock from its first purchase on.
  - *Vendors* serve one branch or all of them. Staff add vendors for their own branch; only the administrator can change which branch a vendor serves. Each vendor is registered for VAT, for PAN, or not registered.
  - *Purchases* are entered one supplier bill at a time, with all its items. Every line gets a lot number (LOT000001). The vendor's registration suggests a VAT, PAN or estimated bill and rules out what the vendor can't give. An estimated bill is for the record only and may have no number.
  - The discount is a percentage or an amount. VAT is only on VAT bills, can be left off, and is calculated after discount on the items ticked as taxed, at the rate in Settings > General. It can't be typed in; each bill keeps the rate it was recorded with.
  - A bill can't be edited; a wrong one is voided with a reason, which takes its items out of stock again, unless they were already handed over. The same bill number of a vendor is refused within six months.
  - *Usage* is what the inventory manager hands over to a department, with the staff member who received it, the date and the time. Staff with *Request items* ask for items under **Inventory > Item Requests**; people with *Inventory* are notified and hand over all or part of it, or decline with a reason. Items can also be handed over without a request.
  - Purchases from before bills became bills with one line and no type. Older usage has no department or receiver.
- Dates are shown in AD (Gregorian). Times use Nepal time (Asia/Kathmandu).

## Not in this release

- Online card, eSewa and Khalti payments (shown as "coming soon"; bookings are pay-at-resort).
- Bikram Sambat (BS) date display.
- Payroll and attendance for staff.

using GodValley.Application.Abstractions;
using GodValley.Domain.Cms;
using GodValley.Domain.Inventory;
using GodValley.Domain.Packages;
using GodValley.Domain.Restaurant;
using GodValley.Domain.Rooms;
using GodValley.Domain.Settings;
using GodValley.Domain.Staff;
using GodValley.Infrastructure.Identity;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace GodValley.Infrastructure.Persistence;

/// <summary>
/// Applies migrations and creates the starting data: roles, the first admin login, resort settings and
/// the catalogue (rooms, packages, menu, tables, website text) taken from the approved designs.
/// Every step only runs when its table is empty, so it is safe to run on each start-up.
/// </summary>
public class DbSeeder(AppDbContext db, UserManager<ApplicationUser> users, RoleManager<IdentityRole> roles, IRoleAccess access, IStaffBranches staffBranches,
    IConfiguration config,
    ILogger<DbSeeder> logger)
{
    public async Task SeedAsync(CancellationToken ct = default)
    {
        await SeedDataAsync(ct);
        await staffBranches.ReloadAsync(ct);
    }

    private async Task SeedDataAsync(CancellationToken ct)
    {
        await db.Database.MigrateAsync(ct);
        await SeedRolesAsync(ct);
        await SeedIdentityAsync();
        await SeedSettingsAsync(ct);
        // Sample rooms, menu, packages, lookups and website text. Turn off with Seed:DemoData=false for a live site
        // that starts empty, otherwise anything deleted there comes back on the next restart.
        if (!config.GetValue("Seed:DemoData", true))
        {
            await db.SaveChangesAsync(ct);
            return;
        }
        await SeedLookupsAsync(ct);
        await SeedRoomsAsync(ct);
        await SeedPackagesAsync(ct);
        await SeedRestaurantAsync(ct);
        await SeedOrganisationAsync(ct);
        await SeedInventoryAsync(ct);
        await SeedCmsAsync(ct);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Creates the built-in roles that are missing. The access of existing ones is left as the administrator set it.</summary>
    private async Task SeedRolesAsync(CancellationToken ct)
    {
        foreach (var name in Roles.BuiltIn.Select(r => r.Name).Append(Roles.Customer))
            if (!await roles.RoleExistsAsync(name)) await roles.CreateAsync(new IdentityRole(name));

        var existing = await db.StaffRoles.Select(r => r.Name).ToListAsync(ct);
        foreach (var (name, description, permissions) in Roles.BuiltIn.Where(r => !existing.Contains(r.Name)))
            db.StaffRoles.Add(new StaffRole(name, description, permissions, isBuiltIn: true));
        await db.SaveChangesAsync(ct);
        await access.ReloadAsync(ct);
    }

    private async Task SeedIdentityAsync()
    {
        var email = config["Seed:AdminEmail"] ?? "admin@godvalley.com.np";
        var userName = config["Seed:AdminUserName"] ?? "admin";
        if (await users.FindByNameAsync(userName) is not null) return;
        var password = config["Seed:AdminPassword"];
        if (string.IsNullOrWhiteSpace(password))
        {
            logger.LogWarning("Seed:AdminPassword is not set, so no admin login was created. Set it and restart.");
            return;
        }
        var admin = new ApplicationUser { UserName = userName, Email = email, EmailConfirmed = true, FullName = "Resort Administrator" };
        var result = await users.CreateAsync(admin, password);
        if (!result.Succeeded)
        {
            logger.LogError("Could not create admin: {Errors}", string.Join("; ", result.Errors.Select(e => e.Description)));
            return;
        }
        await users.AddToRoleAsync(admin, Roles.Admin);
        logger.LogInformation("Created admin login '{UserName}'.", userName);
    }

    private async Task SeedSettingsAsync(CancellationToken ct)
    {
        if (!await db.ResortProfiles.AnyAsync(ct))
        {
            var p = new ResortProfile();
            p.UpdateContact("God Valley Resort & Restaurant", "Vedetar-5, Dharan, Sunsari, Nepal", "+977 9842491807, 025 523988",
                "info@godvalley.com.np", "reservation@godvalley.com.np", null, "https://facebook.com", "https://instagram.com",
                "https://tripadvisor.com", null);
            db.ResortProfiles.Add(p);
        }
    }

    private async Task SeedLookupsAsync(CancellationToken ct)
    {
        if (!await db.CancellationReasons.AnyAsync(ct))
        {
            db.CancellationReasons.AddRange(
                new CancellationReason("GUEST", "Guest changed plans", CancellationScope.Any),
                new CancellationReason("NOSHOW", "Guest did not arrive", CancellationScope.Booking),
                new CancellationReason("DUP", "Duplicate entry", CancellationScope.Any),
                new CancellationReason("WRONG", "Wrong order entered", CancellationScope.FoodOrder),
                new CancellationReason("UNAVAIL", "Item not available", CancellationScope.FoodOrder),
                new CancellationReason("WEATHER", "Weather or road conditions", CancellationScope.Booking));
        }
    }

    private async Task SeedRoomsAsync(CancellationToken ct)
    {
        if (await db.Rooms.AnyAsync(ct)) return;

        string[] common = ["Free Wi-Fi", "LED TV", "Hot shower", "Tea/coffee maker", "Towels & bathrobe", "Room service"];

        Room Make(string code, string name, decimal rate, int adults, int children, string tagline, string bed, string size,
            string description, string[] images, string[] extra, string prefix, int units, bool featured)
        {
            var room = new Room(code, name);
            var details = new RoomDetails(rate, adults, children)
            {
                Tagline = tagline, Description = description, BedInfo = bed, Size = size, Amenities = common.Concat(extra), Images = images,
                IsFeatured = featured,
            };
            for (var i = 1; i <= units; i++) room.AddUnit($"{prefix}{100 + i}", $"{prefix}{100 + i}", null, details);
            db.Rooms.Add(room);
            return room;
        }

        Make("STD-BB", "Standard Room", 3000, 2, 1, "Comfort with a view of the hills", "1 double bed", "20 sq. m",
            "A cosy room with everything you need for a restful stay: a comfortable double bed, a work desk and a private bathroom with hot shower. Breakfast is included.",
            ["/images/rooms/standard-1.jpg", "/images/rooms/standard-2.jpg"], ["AC", "Breakfast included"], "S", 6, false);
        Make("DLX-BB", "Deluxe Room", 5000, 2, 1, "Misty Mount is truly a home away from home", "1 king bed", "28 sq. m",
            "Our deluxe rooms combine warm Nepali hospitality with modern comfort. Wake up to the mountains, enjoy a lounge corner and a spacious bathroom. Breakfast is included.",
            ["/images/rooms/deluxe-1.jpg", "/images/rooms/deluxe-2.jpg"], ["AC", "Balcony", "Mini bar", "Breakfast included"], "D", 8, true);
        Make("DLX-TWN", "Deluxe Twin Room", 5500, 3, 1, "Two beds, one great view", "2 double beds", "30 sq. m",
            "Ideal for friends or a small family, with two double beds, a seating area and garden views.",
            ["/images/rooms/twin-1.jpg", "/images/rooms/twin-2.jpg"], ["AC", "Garden view"], "T", 4, false);
        Make("FAM", "Family Room", 8000, 4, 2, "Space for the whole family", "2 double beds + sofa bed", "40 sq. m",
            "A large room with space for everyone, two double beds, a sofa bed and a sit-out terrace.",
            ["/images/rooms/family-1.jpg"], ["AC", "Sit-out terrace", "In-room refrigerator"], "F", 4, true);
        Make("KING", "King's Suite", 12000, 4, 2, "Experience the luxury", "2 king beds", "30ft x 50ft",
            "The King's Suite takes its inspiration from the private abodes of the Malla kings. It has an open-air terrace, a separate living area and an endless view of the valley from its private sun deck.",
            ["/images/rooms/king-1.jpg", "/images/rooms/suite-1.jpg"],
            ["24-hour in-room dining", "Personal terrace with sun lounger", "Daily fruit platter", "Personal bar", "Home theatre", "Safe lock", "Mountain view"], "K", 2, true);
        Make("ROYAL", "Royal Suite", 15000, 4, 2, "Set magnificently over three floors", "1 king bed + day beds", "250 sq. m",
            "The Royal Suite is set over three floors with an entrance foyer, a living area with diwan day beds and a writing desk, a sky lounge overlooking the valley and a private sun deck.",
            ["/images/rooms/royal-1.jpg", "/images/rooms/royal-2.jpg"],
            ["Bottle of wine or champagne", "24-hour personal host on request", "Natural Himalayan bathroom amenities", "Daily fresh flowers", "Sky lounge"], "R", 1, true);
    }

    private async Task SeedPackagesAsync(CancellationToken ct)
    {
        if (!await db.Packages.AnyAsync(ct))
        {
            Package Make(string code, string title, string subtitle, decimal rate, int days, int nights, string description,
                string[] images, string[] includes, int order)
            {
                var p = new Package(code, title, rate, days, nights);
                p.Update(title, subtitle, description, rate, days, nights);
                p.SetImages(images);
                p.SetInclusions(includes);
                p.SetVisibility(true, order);
                db.Packages.Add(p);
                return p;
            }

            Make("WINTER", "Winter Package", "Experience our Winter Package", 5000, 6, 5,
                "Explore the art and architecture of the medieval centres of Kathmandu, and experience the luxury of staying in an award-winning living museum. Then escape to the country and take in the infinite charms of rural Nepal while enjoying a holistic lifestyle: yoga and meditation, cookery, hiking or simply getting back to nature at our luxurious retreat.",
                ["/images/packages/winter.jpg", "/images/site/winter-lodge.jpg"],
                ["24 hours in-room dining", "Bottle of wine or champagne of your choice", "Daily fruit platter", "Traditional Nepali canapés on arrival",
                 "Daily fresh flowers", "High speed Wi-Fi", "Sky lounge overlooking the valley", "Spectacular mountain view"], 1);
            Make("JUNGLE", "Jungle Cruise Expedition", "Into the wild", 5500, 2, 1,
                "A guided expedition through the jungle with a safari, an elephant ride and an evening campfire with barbecue under the stars.",
                ["/images/packages/kayak.jpg", "/images/packages/rafting.jpg"],
                ["Standard room for the stay", "Welcome drinks & snacks", "Jungle safari", "Elephant ride", "BBQ 1 kg of your choice", "Campfire", "Dinner", "Breakfast"], 2);
            Make("RELAX", "Relaxation Package", "Escape into a world of peace", 6500, 3, 2,
                "Escape into a world of peace and tranquillity and rediscover yourself through yoga, an ancient-style massage and slow mornings in the hills.",
                ["/images/packages/spa.jpg", "/images/services/spa.jpg"],
                ["Daily yoga session", "One 60-minute massage", "Herbal tea ritual", "Breakfast and dinner"], 3);
            Make("REJUV", "Rejuvenation Package", "Recharge body and mind", 4500, 2, 1,
                "A short break to recharge: guided nature walks, a meditation session and a spa treatment.",
                ["/images/packages/glamping.jpg", "/images/services/yoga.jpg"],
                ["Guided nature walk", "Meditation session", "Spa treatment", "Breakfast"], 4);
        }
        if (!await db.AdditionalServices.AnyAsync(ct))
        {
            var breakfast = new AdditionalService("BRK", "Breakfast", 500, ServicePricingUnit.PerGuestPerNight);
            breakfast.Update("Breakfast", "A hearty Nepali and continental breakfast buffet served every morning.", 500,
                ServicePricingUnit.PerGuestPerNight, true, false);
            breakfast.SetImage("/images/food/platter.jpg");
            var airport = new AdditionalService("AIR", "Airport Transport", 800, ServicePricingUnit.PerVehicle);
            airport.Update("Airport Transport",
                "Seamless and reliable transfers to and from the airport with well-maintained vehicles and professional drivers.", 800,
                ServicePricingUnit.PerVehicle, true, false);
            airport.SetCreatesTask(true);
            airport.SetImage("/images/site/valley.jpg");
            var spa = new AdditionalService("SPA", "SPA", 2000, ServicePricingUnit.PerGuest);
            spa.Update("SPA",
                "A yoga-inspired ancient massage that combines active massage techniques with passive yogic stretches to leave you feeling rejuvenated.",
                2000, ServicePricingUnit.PerGuest, true, true);
            spa.SetImage("/images/services/spa.jpg");
            var campfire = new AdditionalService("CAMP", "Campfire & BBQ", 1500, ServicePricingUnit.PerBooking);
            campfire.Update("Campfire & BBQ", "An evening campfire with a barbecue of your choice.", 1500, ServicePricingUnit.PerBooking, true, false);
            campfire.SetImage("/images/services/camping.jpg");
            db.AdditionalServices.AddRange(breakfast, airport, spa, campfire);
        }
    }

    private async Task SeedRestaurantAsync(CancellationToken ct)
    {
        if (!await db.FoodCategories.AnyAsync(ct))
        {
            var cats = new[] { ("Snacks", "SNK"), ("Nepali", "NEP"), ("Indian", "IND"), ("Chinese", "CHN"), ("MoMo's", "MOMO"), ("Continental", "CONT"),
                ("Veg", "VEG"), ("Dessert", "DSRT"), ("Drinks", "DRNK") }
                .Select((c, i) => new FoodCategory(c.Item1, c.Item2, i, c.Item2 == "DRNK" ? PrepStation.Bar : PrepStation.Kitchen)).ToList();
            db.FoodCategories.AddRange(cats);
            FoodCategory C(string code) => cats.First(c => c.ShortCode == code);

            void D(string title, string cat, decimal rate, string desc, string? image = null, bool special = false)
            {
                var d = new Dish(title, C(cat).Id, rate);
                d.Update(title, C(cat).Id, desc, rate, true, special);
                d.SetImage(image);
                db.Dishes.Add(d);
            }

            D("Chicken Chilly Boneless", "CHN", 400, "Crispy chicken tossed with peppers, onion and chilli", "/images/food/grill.jpg", true);
            D("Sour Chicken Lemon", "CONT", 800, "Chicken, lemon and tomatoes", "/images/food/steak.jpg", true);
            D("Chicken Curry", "IND", 500, "Chicken, onion, tomato and house spices", "/images/food/curry.jpg");
            D("Chicken Tandoori", "IND", 200, "Clay-oven roasted chicken (quarter)", "/images/food/grill.jpg");
            D("Mutton Biryani", "IND", 500, "Fragrant basmati rice with slow-cooked mutton", "/images/food/biryani.jpg", true);
            D("Plain Naan", "IND", 50, "Fresh from the tandoor");
            D("Dal Bhat Set (Veg)", "NEP", 450, "Rice, lentils, seasonal vegetables, pickle and papad");
            D("Dal Bhat Set (Chicken)", "NEP", 600, "Rice, lentils, chicken curry, greens and pickle");
            D("Chicken MoMo (Steam)", "MOMO", 300, "Ten dumplings with tomato-sesame achar");
            D("Buff MoMo (Jhol)", "MOMO", 320, "Dumplings in a warm spiced soup");
            D("Veg MoMo (Fried)", "MOMO", 260, "Crispy vegetable dumplings");
            D("Chicken Burger", "SNK", 250, "Grilled chicken, lettuce, tomato, house sauce");
            D("Double Chicken Roll", "SNK", 325, "Kathi roll with two fillings of chicken");
            D("French Fries", "SNK", 180, "Crispy salted fries");
            D("Veg Olive Pizza", "CONT", 590, "Tomato, mozzarella, olives and peppers", "/images/food/pizza.jpg");
            D("Pasta Arrabbiata", "VEG", 500, "Penne in a spicy tomato sauce");
            D("Chicken Fried Rice", "CHN", 350, "Wok-fried rice with chicken and vegetables");
            D("Thukpa", "NEP", 300, "Himalayan noodle soup");
            D("Gulab Jamun", "DSRT", 150, "Two pieces in warm syrup");
            D("Ice Cream (2 scoops)", "DSRT", 200, "Vanilla, chocolate or strawberry");
            D("Masala Tea", "DRNK", 80, "Spiced milk tea");
            D("Fresh Lime Soda", "DRNK", 150, "Sweet or salted");
            D("Coke", "DRNK", 100, "330 ml");
        }
        if (!await db.DiningTables.AnyAsync(ct))
        {
            var tables = new[] { ("Alpha-1", "A1", 2), ("Alpha-2", "A2", 2), ("Alpha-3", "A3", 4), ("Alpha-4", "A4", 4), ("Alpha-5", "A5", 4),
                ("Beta-1", "B1", 6), ("Beta-2", "B2", 6), ("Beta-3", "B3", 8), ("Garden-1", "G1", 4), ("Garden-2", "G2", 10) };
            db.DiningTables.AddRange(tables.Select(t => new DiningTable(t.Item1, t.Item2, t.Item3)));
        }
    }

    private async Task SeedOrganisationAsync(CancellationToken ct)
    {
        if (await db.Departments.AnyAsync(ct)) return;
        var branch = new Branch("Dharan", "Vedetar-5, Dharan, Sunsari, Nepal");
        branch.UpdateContact("+977 9842491807, 025 523988", "info@godvalley.com.np", "reservation@godvalley.com.np", null);
        db.Branches.Add(branch);
        // The sample rooms and tables added above are all at this branch.
        foreach (var room in db.Rooms.Local) room.PlaceUnassignedUnits(branch.Id);
        foreach (var table in db.DiningTables.Local.Where(t => t.BranchId is null)) table.SetBranch(branch.Id);
        foreach (var (t, c) in new[] { ("Management", "MGMT"), ("Front Office", "FO"), ("House Keeping", "HK"), ("Kitchen", "KCHN"),
                     ("Restaurant", "REST"), ("Accounts", "ACC"), ("Storage", "STG") })
            db.Departments.Add(new Department(t, c));
        foreach (var (t, c) in new[] { ("Manager", "MGR"), ("Supervisor", "SPV"), ("Receptionist", "RCP"), ("Head Chef", "HC"), ("Waiter", "WT"),
                     ("Head Maid", "HM"), ("Cashier", "CSH") })
            db.Designations.Add(new Designation(t, c));
    }

    private async Task SeedInventoryAsync(CancellationToken ct)
    {
        if (await db.Units.AnyAsync(ct)) return;
        db.Units.AddRange(new UnitOfMeasure("Kilogram", "kg"), new UnitOfMeasure("Litre", "L"), new UnitOfMeasure("Piece", "pcs"),
            new UnitOfMeasure("Packet", "pkt"), new UnitOfMeasure("Bottle", "btl"));
    }

    private static string GalleryCategory(int photo) => photo switch
    {
        2 or 9 or 10 or 12 or 17 => "Pool",
        7 or 11 or 18 => "Restaurant",
        14 => "SPA",
        _ => "Resort",
    };

    private async Task SeedCmsAsync(CancellationToken ct)
    {
        // Page texts are not seeded: SiteCatalog holds the standard content that shows until it is edited.
        if (!await db.GalleryImages.AnyAsync(ct))
        {
            for (var i = 1; i <= 18; i++)
                db.GalleryImages.Add(new GalleryImage($"/images/gallery/g{i:00}.jpg", null, GalleryCategory(i), i));
        }
        if (!await db.Testimonials.AnyAsync(ct))
        {
            db.Testimonials.Add(new Testimonial("Aleyena Shrestha",
                "After a construction project took longer than expected, my husband, my daughter and I needed a place to stay for a few nights. The neighbourhood and the type of housing options available were great and we absolutely loved our vacation at God Valley.", 4));
            db.Testimonials.Add(new Testimonial("Rohan Karki",
                "The staff treated us like family. The food was excellent and the view of the mountains from our room was unforgettable.", 5));
        }
    }
}

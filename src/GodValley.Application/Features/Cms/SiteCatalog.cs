using GodValley.Application.Common;

namespace GodValley.Application.Features.Cms;

/// <summary>
/// Every section of the public website that can be edited in the Website CMS, with the standard text and pictures from the
/// design. A page shows the standard content until the section is edited, so a new or emptied database still gives a complete site.
/// Rooms, packages, dishes, gallery photos, reviews and contact details are not here: those come from their own admin screens.
/// </summary>
public static class SiteCatalog
{
    private const string Icons = "/images/design/";

    /// <summary>Icons offered in the admin panel. A picture can be uploaded instead.</summary>
    public static readonly IReadOnlyList<string> IconChoices = new[]
        {
            "travel", "catering", "bedroom", "laundry", "transport", "cocktail", "cafe", "wifi", "restaurant", "waiter", "pool", "pets",
            "chromecast", "barbecue", "washing", "meeting", "campfire", "hotel-star", "door-lock", "doorman",
        }.Select(Icon).ToList();

    public static readonly IReadOnlyList<SitePageDef> Pages =
    [
        new("HOME", "Home", "", [
            new("HOME", "hero", "Top picture", new("Heading", "Line under the heading", Image: "Background picture", Link: true),
                new("A Place to Make Unforgettable Memories.", "Disappear into the Lap of Nature", null, "/images/site/hero.jpg", "CREATE YOUR MEMORY", "booking"),
                new("picture to fade to", new(Image: "Picture"), [new(Image: "/images/site/valley.jpg"), new(Image: "/images/site/winter-lodge.jpg")], 5)),
            new("HOME", "features", "Three highlight cards", new(), new(),
                new("card", new("Heading", Body: "Text", Image: "Picture"),
                [
                    new("Rooms of God Valley", null, "God Valley is truly a home away from home. A charming lobby welcomes you and instantly you feel at home!", "/images/site/terrace.jpg"),
                    new("Swim in Nature", null, "A midsummer night's dream, a classic right? You bet it is. The stay at the resort offers the king-size gorgeous pool!", "/images/services/pool-night.jpg"),
                    new("The Great Dining", null, "The dining experience at God Valley is a gourmet's delight! Indulge in different cuisines, remember you are holidaying!", "/images/site/winter-lodge.jpg"),
                ], 6)),
            new("HOME", "heritage", "Rich in heritage", new("Script heading", Body: "Text", Image: "Background picture", Link: true),
                new("Rich in Heritage. Best in Comfort", null, "With the everlasting beauty that stood for many years comes a fine resort to serve its name",
                    "/images/site/snow-mountains.jpg", "PLAN YOUR HOLIDAY HERE", "packages")),
            new("HOME", "services", "Our services", new("Heading", "Small line above the heading"), new("Discover Our Services", "WHAT WE DO"),
                new("service", new("Name", Body: "Text", Image: "Icon", IconPicker: true),
                [
                    new("Travel Plan", null, "Let our hosts plan your sightseeing, hikes and day trips around the hills.", Icon("travel")),
                    new("Catering Service", null, "Weddings, parties and company events, all catered by our own kitchen.", Icon("catering")),
                    new("Fine Bedrooms", null, "Comfortable rooms and suites to rest in after a long day outdoors.", Icon("bedroom")),
                    new("Laundry", null, "Laundry and dry cleaning for our guests, brought back to your room.", Icon("laundry")),
                    new("Transportation", null, "Airport pick-up and drop, and local transfers whenever you need them.", Icon("transport")),
                    new("Bar & Drink", null, "Local and international drinks by the pool and in the lounge.", Icon("cocktail")),
                ])),
            new("HOME", "rooms", "Rooms heading", new("Script heading"), new("Glance at some of our Finest")),
            new("HOME", "deal", "Best deal box", new("Heading", Body: "Text (leave an empty line between paragraphs)", Image: "Picture", Link: true),
                new("GET THE BEST DEAL", null,
                    "Get irresistible offers from God Valley Resort. We have special packages for winter and also an off season package. Reserve now to avail the early bird offers!\n\nThis experience will be worth in your lifetime.\n\nGet away from the hustle and bustle of the city & venture into wilderness safely from God Valley.",
                    "/images/site/dining-hall.jpg", "Have Questions? Lets Get Connected", "contact")),
            new("HOME", "nature", "Wide picture behind the deal box", new("Script line", Image: "Picture"), new("One with Serene Nature", null, null, "/images/site/village.jpg")),
            new("HOME", "reviews", "Reviews heading", new("Heading", "Small line above the heading"), new("Our Delightful Customer's Words", "TESTIMONIALS")),
            new("HOME", "gallery", "Gallery heading", new("Heading", "Script line", Link: true), new("OUR GALLERY", "Some Memories Shared", null, null, "View More", "gallery")),
        ]),
        new("ABOUT", "About us", "about", [
            new("ABOUT", "intro", "Page heading", new("Large heading", "Script line", Body: "Small script line above the heading"),
                new("Resort God Valley", "Let us Explore Somethings About Us", "Welcome to")),
            new("ABOUT", "story", "About our resort", new("Heading", "Bold line", "Text", "Background picture", true),
                new("About Our Resort", "Let us serve you with all the fun we provide. Create your precious memories with us.",
                    "God Valley Resort & Restaurant's staff know their customers love to eat in their room by placing the order by room service. Certainly, it is a luxurious way of enjoying the stay. We pamper our guests and make sure they are served nourishing, comforting, hot meals in their rooms, and we take care of everything afterwards.",
                    "/images/site/sand.jpg", "Lets Get Started", "booking")),
            new("ABOUT", "amenities", "Amenities", new("Heading", "Script line"), new("AMENITIES", "Smooth Services"),
                new("amenity", new("Name", Image: "Icon", IconPicker: true),
                [
                    new("Free Breakfast", Image: Icon("cafe")), new("Free Internet Access", Image: Icon("wifi")), new("On-site Restaurant", Image: Icon("restaurant")),
                    new("Room Service", Image: Icon("waiter")), new("Swimming Pool", Image: Icon("pool")), new("Pet Friendly", Image: Icon("pets")),
                    new("In-Room Chromecast", Image: Icon("chromecast")), new("Barbecue", Image: Icon("barbecue")), new("Laundry", Image: Icon("washing")),
                    new("Meeting Facility", Image: Icon("meeting")), new("Campfire", Image: Icon("campfire")),
                ])),
            new("ABOUT", "features", "Feature lists", new(), new(),
                new("list", new("Heading", Body: "Entries, one per line", Image: "Icon", IconPicker: true),
                [
                    new("Resort Features", null, "Free Wi-Fi everywhere\nFree parking for in-house guests\nFree breakfast\nOutdoor swimming pool\nHosts available 24/7 with local city tips\nRemote printing\nAirport transport (charges apply)\nFlexible and stylish event spaces\nLaundry and dry-cleaning services", Icon("hotel-star")),
                    new("Room Features", null, "Guestrooms and suites\nRooms with sit out terrace\n55-inch swiveling HDTV\nLarge workspace area\nIndividual climate control\nIn-room refrigerator\nIn-room safety deposit box\nTea/coffee maker\nHair dryer", Icon("door-lock")),
                    new("Services", null, "Concierge\nDifferent occasional packages\nTransport services (pick & drop)\nHiking, touring guides\nExtra activities and many more", Icon("doorman")),
                ], 6)),
            new("ABOUT", "offers", "What we offer", new("Heading", "Script line"), new("What we Offer", "Luxury at your Palm"),
                new("offer", new("Heading", Body: "Text", Image: "Picture", Link: true),
                [
                    new("Spa Salon", null, "Ancient-style massages, yoga and treatments to help you unwind.", "/images/site/spa-candles.jpg", "BOOK NOW", "booking"),
                    new("Restaurant", null, "Nepali, Indian, Chinese and continental dishes, with a dinner special every night.", "/images/site/banquet.jpg", "DINNER WITH SPECIAL", "restaurant/reserve"),
                    new("Camping", null, "Campfires, tents under the stars and guided hikes in the hills.", "/images/packages/glamping.jpg", "BOOK NOW", "booking"),
                ], 9)),
            new("ABOUT", "memories", "Memories", new("Script heading"), new("Some Memories Shared"),
                new("photo", new("Description", Image: "Picture"),
                [
                    new("Friends celebrating together", Image: "/images/gallery/g16.jpg"), new("A dip in the lake", Image: "/images/gallery/g15.jpg"),
                    new("By the pool", Image: "/images/gallery/g12.jpg"), new("Smiles all around", Image: "/images/gallery/g13.jpg"), new("An evening out", Image: "/images/gallery/g14.jpg"),
                ], 15)),
        ]),
        new("CONTACT", "Contact us", "contact", [
            new("CONTACT", "intro", "Page heading", new("Large heading", "Script line"), new("Our God Valley", "We are Here for You")),
            new("CONTACT", "about", "About the resort", new("Heading", Body: "Text", Image: "Picture"),
                new("The God Valley Resort & Restaurant", null,
                    "Is a holistic experience reflecting Nepal's ancient philosophy of respect for nature and one's self. The grounds offer panoramic views of the hills and surrounding valleys. The property is designed in the spirit of a traditional Nepali village, with trails, glades and terraced farms within verdant woodland. This is a place to explore and live with nature.",
                    "/images/site/valley.jpg")),
            new("CONTACT", "map", "Map", new("Heading", Image: "Picture shown until a map link is set in Settings, General"), new("Lets Get Here", null, null, "/images/site/map.jpg")),
            new("CONTACT", "form", "Message form", new("Heading", "Line under the heading", Image: "Background picture"),
                new("Let us fulfill Your Curiosity", "Our team would be happy to assist you with any enquiries.", null, "/images/site/mountains.jpg")),
        ]),
        new("GALLERY", "Portfolio / Gallery", "gallery", [
            new("GALLERY", "intro", "Page heading", new("Large heading", "Script line"), new("OUR GALLERY", "Some Memories Shared")),
            new("GALLERY", "promo", "Restaurant box", new("Heading", "Small line above the heading", Link: true),
                new("Indulge in exceptional & Local Foodies", "EAT & DRINK", null, null, "BOOK NOW", "restaurant/reserve"),
                new("picture", new("Description", Image: "Picture"),
                    [new("Restaurant terrace", Image: "/images/gallery/g11.jpg"), new("Fresh food on the table", Image: "/images/food/platter.jpg")], 2)),
        ]),
        new("ROOMS", "Rooms", "rooms", [
            new("ROOMS", "intro", "Page heading", new("Large heading", Body: "Text"),
                new("ROOMS & SUITES", null, "A tradition of warmth\n\nStaying at the God Valley Resort is to experience true Nepali hospitality and culture. Nepali customs say a guest is akin to a god and should be treated with reverence and courtesy. God Valley continues this tradition through refined and personalised service.")),
            new("ROOMS", "booking", "Booking box heading", new("Heading"), new("BOOK NOW")),
        ]),
        new("PACKAGES", "Packages", "packages", [
            new("PACKAGES", "intro", "Page heading", new("Large heading", Body: "Text"), new("Explore our Packages")),
        ]),
        new("RESTAURANT", "Restaurant", "restaurant", [
            new("RESTAURANT", "intro", "Page heading", new("Large heading", "Script line"), new("GOD VALLEY RESTAURANT", "One of the best place to Taste . . Anything")),
            new("RESTAURANT", "story", "Our story", new("Heading", Body: "Text"),
                new("TASTEFUL EXPERIENCES SINCE 2000", null, "From steaming momos and dal bhat to continental favourites, our kitchen serves fresh food made with local ingredients. Take your time, enjoy the view of the hills and let us look after you.")),
            new("RESTAURANT", "chef", "Our chef", new("Name", "Job title", Image: "Photo"), new("OUR CHEF", "HEAD CHEF", null, "/images/site/chef.jpg")),
            new("RESTAURANT", "dining", "Eat and drink box", new("Bold text", "Small line above the text", "Text", "Picture", true),
                new("Feeling great and well isn't an extravagance yet a flat out need. Come and share a meal with us.", "EAT & DRINK",
                    "The restaurant of God Valley Resort offers Nepali, Indian, Chinese and continental dishes in a warm and friendly setting. Guests staying with us can also order to their room.",
                    "/images/site/restaurant-window.jpg", "Reservation", "restaurant/reserve")),
            new("RESTAURANT", "specialities", "Specialities heading", new("Heading", "Small line above the heading"), new("Our Main Dishes", "OUR SPECIALITIES")),
            new("RESTAURANT", "highlights", "Menu highlights heading", new("Heading", "Small line above the heading", Link: true),
                new("Menu Highlights", "DINE & DRINKS", null, null, "OUR FULL MENU", "restaurant/menu")),
        ]),
        new("MENU", "Menu", "restaurant/menu", [
            new("MENU", "intro", "Page heading", new("Large heading", "Script line"), new("OUR MENU", "One of the best place to Taste . . Anything")),
            new("MENU", "promo", "Dish of the house", new("Large heading", "Small line above the heading", "Text (leave an empty line between the two columns)", "Picture (without background)"),
                new("Our Main Dishes Chicken pana", "DINE & DRINKS",
                    "Tender chicken from the pan, served hot with fresh vegetables and herbs.\n\nAsk our team what the kitchen recommends today.", "/images/site/pan.png")),
        ]),
        new("BOOKING", "Booking pages", "booking", [
            new("BOOKING", "intro", "Room booking heading", new("Large heading"), new("RESERVATION & BOOKING")),
            new("BOOKING", "services", "Services heading", new("Script heading"), new("Explore our Exquisite Services")),
            new("BOOKING", "finalize", "Last step heading", new("Large heading"), new("FINALIZE YOUR BOOKING")),
            new("BOOKING", "table", "Table reservation page", new("Large heading"), new("Restaurant RESERVATION"), Route: "restaurant/reserve"),
            new("BOOKING", "enquiry", "Package enquiry page", new("Large heading"), new("PACKAGE RESERVATION")),
        ]),
        new("SHARED", "Header, footer and shared boxes", "", [
            new("SHARED", "offers", "Offers sign-up bar", new(Body: "Text, one line per row"), new(null, null, "SIGNUP\nFOR EXCLUSIVE OFFERS\nFROM US")),
            new("SHARED", "newsletter", "Newsletter box", new("Script heading", "Line under the heading"), new("News Letter", "Subscribe the newsletter to get updated to news and promotions"), Route: "gallery"),
            new("SHARED", "guest", "Be our guest box", new("Heading", "Line under the heading", Link: true), new("BE OUR GUEST", "Book with us for the best available rate", null, null, "BOOK NOW", "booking")),
            new("SHARED", "footer", "Footer text", new("Heading", "Name of the resort", "Text"),
                new("ABOUT US", "GOD VALLEY RESORT & RESTAURANT", "where Enchantment meets timeless elegance.\nEach exquisite piece is meticulously handcrafted to capture\nthe ethereal beauty of the fairy realm.\n\nWelcome\nto the realm of\nGod Valley Resort & Restaurant\nWhere Your Happily Ever After Begins.")),
            new("SHARED", "login", "Sign in page", new("Script heading", "Line under the heading"), new("Welcome", "Login to immerse in our Hospitality & your vacation details."), Route: "Account/Login"),
            new("SHARED", "register", "Create account page", new("Script heading", "Line under the heading"), new("Welcome", "Create your account to know us and our services in depth"), Route: "Account/Register"),
        ]),
    ];

    public static SitePageDef Page(string key) =>
        Pages.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? throw new NotFoundException("Page");

    public static SiteSectionDef Section(string page, string key) =>
        Page(page).Sections.FirstOrDefault(s => s.Key.Equals(key, StringComparison.OrdinalIgnoreCase)) ?? throw new NotFoundException("Section");

    private static string Icon(string name) => $"{Icons}{name}.png";
}

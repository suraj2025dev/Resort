using GodValley.Domain.Common;

namespace GodValley.Domain.Cms;

/// <summary>
/// An editable piece of website content. It is either a section of a page (for example HOME / hero) or, when
/// <see cref="Section"/> is set, one entry in a section's list (for example a service on the home page).
/// </summary>
public class ContentBlock : AggregateRoot
{
    public string Page { get; private set; } = "";
    public string Key { get; private set; } = "";
    /// <summary>The key of the section this entry belongs to, or null when the block is a section itself.</summary>
    public string? Section { get; private set; }
    public string? Title { get; private set; }
    public string? Subtitle { get; private set; }
    public string? Body { get; private set; }
    public string? Image { get; private set; }
    /// <summary>Text of the section's button. Null means it was never set, empty means the button was removed.</summary>
    public string? LinkText { get; private set; }
    public string? LinkUrl { get; private set; }
    public bool IsHidden { get; private set; }
    public int DisplayOrder { get; private set; }
    /// <summary>True once the section's list was changed, so an empty list means "nothing" and not "use the standard entries".</summary>
    public bool HasOwnItems { get; private set; }

    private ContentBlock() { }

    public ContentBlock(string page, string key, string? title, string? subtitle, string? body, string? image, int displayOrder = 0, string? section = null)
    {
        Page = Guard.NotEmpty(page, "Page", 50).ToUpperInvariant();
        Key = Guard.NotEmpty(key, "Key", 80).ToLowerInvariant();
        Section = Guard.Optional(section, "Section", 80)?.ToLowerInvariant();
        Update(title, subtitle, body, image);
        DisplayOrder = displayOrder;
    }

    public void Update(string? title, string? subtitle, string? body, string? image)
    {
        Title = Guard.Optional(title, "Title", 300);
        Subtitle = Guard.Optional(subtitle, "Subtitle", 300);
        Body = Guard.Optional(body, "Content", 8000);
        Image = Guard.Optional(image, "Picture", 500);
    }

    public void SetLink(string? text, string? url)
    {
        LinkText = Guard.Optional(text, "Button text", 100) ?? "";
        var link = Guard.Optional(url, "Button link", 500);
        if (link is not null && !IsSafeLink(link))
            throw new DomainException("Links must be a page of this website (for example booking) or start with https://, mailto: or tel:.");
        LinkUrl = link;
    }

    public void SetHidden(bool hidden) => IsHidden = hidden;
    public void MoveTo(int displayOrder) => DisplayOrder = displayOrder;
    public void KeepOwnItems() => HasOwnItems = true;

    private static bool IsSafeLink(string link)
    {
        foreach (var scheme in new[] { "https://", "http://", "mailto:", "tel:" })
            if (link.StartsWith(scheme, StringComparison.OrdinalIgnoreCase)) return true;
        return !link.Contains(':') && !link.StartsWith("//") && !link.Contains('\\');
    }
}

public class GalleryImage : AggregateRoot
{
    public string Url { get; private set; } = "";
    public string? Caption { get; private set; }
    public string Category { get; private set; } = "General";
    public int DisplayOrder { get; private set; }
    public bool IsActive { get; private set; } = true;

    private GalleryImage() { }

    public GalleryImage(string url, string? caption, string category, int displayOrder)
    {
        Url = Guard.NotEmpty(url, "Image", 500);
        Update(caption, category, displayOrder, true);
    }

    public void Update(string? caption, string category, int displayOrder, bool isActive)
    {
        Caption = Guard.Optional(caption, "Caption", 200);
        Category = Guard.NotEmpty(category, "Category", 50);
        DisplayOrder = displayOrder;
        IsActive = isActive;
    }
}

/// <summary>A guest's review. The words and the rating are the customer's own; staff only choose whether the website shows it.</summary>
public class Testimonial : AggregateRoot
{
    public const int MaxLength = 1500;

    public string AuthorName { get; private set; } = "";
    public string Quote { get; private set; } = "";
    public int Rating { get; private set; }
    /// <summary>True when the website shows it.</summary>
    public bool IsActive { get; private set; }
    /// <summary>The customer's login. Null for reviews from before customers wrote them on the website.</summary>
    public string? CustomerUserId { get; private set; }
    /// <summary>When staff last chose to show or hide it. Null while a customer's review waits for that.</summary>
    public DateTime? DecidedAtUtc { get; private set; }

    public bool IsWaiting => CustomerUserId is not null && DecidedAtUtc is null;

    private Testimonial() { }

    /// <summary>A sample review for the demo content, shown right away.</summary>
    public Testimonial(string authorName, string quote, int rating)
    {
        AuthorName = Guard.NotEmpty(authorName, "Name", 100);
        Quote = Guard.NotEmpty(quote, "Review", MaxLength);
        if (rating is < 1 or > 5) throw new DomainException("Please choose 1 to 5 stars.");
        Rating = rating;
        IsActive = true;
    }

    /// <summary>A review a customer wrote on the website. It stays off the website until staff show it.</summary>
    public static Testimonial FromCustomer(string customerUserId, string authorName, string quote, int rating) =>
        new(authorName, quote, rating) { CustomerUserId = Guard.NotEmpty(customerUserId, "Customer", 450), IsActive = false };

    public void SetShown(bool shown, DateTime nowUtc)
    {
        IsActive = shown;
        DecidedAtUtc = nowUtc;
    }
}

public class NewsletterSubscriber : AggregateRoot
{
    public string Email { get; private set; } = "";
    public bool IsActive { get; private set; } = true;

    private NewsletterSubscriber() { }

    public NewsletterSubscriber(string email)
    {
        email = Guard.NotEmpty(email, "Email", 200).ToLowerInvariant();
        if (!email.Contains('@') || !email.Contains('.')) throw new DomainException("Please enter a valid email address.");
        Email = email;
    }

    public void Unsubscribe() => IsActive = false;
    public void Resubscribe() => IsActive = true;
}

/// <summary>How the person who asked was answered.</summary>
public enum InquiryAnswer { Message = 0, Call = 1, Email = 2, InPerson = 3 }

/// <summary>A message sent from the Contact Us page or an "Inquiry" button. It stays open until staff say how it was concluded.</summary>
public class Inquiry : AggregateRoot
{
    public string Name { get; private set; } = "";
    public string Email { get; private set; } = "";
    public string? Phone { get; private set; }
    public string? Subject { get; private set; }
    public string Message { get; private set; } = "";
    /// <summary>The account of the customer who was signed in when they asked. Without one it can't be answered in the chat.</summary>
    public string? CustomerUserId { get; private set; }
    public bool IsResolved { get; private set; }
    /// <summary>The conclusion. After reopening it is the one from before.</summary>
    public string? ResponseNote { get; private set; }
    /// <summary>Null for inquiries that were resolved before this was recorded.</summary>
    public InquiryAnswer? AnsweredBy { get; private set; }
    public DateTime? ResolvedAtUtc { get; private set; }
    public string? ResolvedByName { get; private set; }

    private Inquiry() { }

    public Inquiry(string name, string email, string? phone, string? subject, string message, string? customerUserId = null)
    {
        Name = Guard.NotEmpty(name, "Name", 150);
        Email = Guard.NotEmpty(email, "Email", 200);
        if (!Email.Contains('@')) throw new DomainException("Please enter a valid email address.");
        Phone = Guard.Optional(phone, "Phone", 30);
        Subject = Guard.Optional(subject, "Subject", 200);
        Message = Guard.NotEmpty(message, "Message", 4000);
        CustomerUserId = customerUserId;
    }

    public void Resolve(InquiryAnswer answeredBy, string? remark, string byName, DateTime nowUtc)
    {
        if (IsResolved) throw new DomainException("This inquiry is already resolved.");
        if (string.IsNullOrWhiteSpace(remark)) throw new DomainException("Write a remark about how the inquiry was concluded before resolving it.");
        if (answeredBy == InquiryAnswer.Message && CustomerUserId is null)
            throw new DomainException("This person has no customer account, so the inquiry can't have been answered in Messages.");
        ResponseNote = Guard.NotEmpty(remark, "Remark", 2000);
        AnsweredBy = answeredBy;
        ResolvedAtUtc = nowUtc;
        ResolvedByName = byName;
        IsResolved = true;
    }

    public void Reopen()
    {
        IsResolved = false;
        AnsweredBy = null;
        ResolvedAtUtc = null;
        ResolvedByName = null;
    }
}

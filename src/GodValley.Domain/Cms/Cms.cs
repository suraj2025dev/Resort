using GodValley.Domain.Common;

namespace GodValley.Domain.Cms;

/// <summary>An editable block of website content, identified by page and key (for example HOME / hero).</summary>
public class ContentBlock : AggregateRoot
{
    public string Page { get; private set; } = "";
    public string Key { get; private set; } = "";
    public string? Title { get; private set; }
    public string? Subtitle { get; private set; }
    public string? Body { get; private set; }
    public string? Image { get; private set; }
    public int DisplayOrder { get; private set; }

    private ContentBlock() { }

    public ContentBlock(string page, string key, string? title, string? subtitle, string? body, string? image, int displayOrder = 0)
    {
        Page = Guard.NotEmpty(page, "Page", 50).ToUpperInvariant();
        Key = Guard.NotEmpty(key, "Key", 80).ToLowerInvariant();
        Update(title, subtitle, body, image);
        DisplayOrder = displayOrder;
    }

    public void Update(string? title, string? subtitle, string? body, string? image)
    {
        Title = Guard.Optional(title, "Title", 300);
        Subtitle = Guard.Optional(subtitle, "Subtitle", 300);
        Body = Guard.Optional(body, "Content", 8000);
        Image = image;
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

public class Testimonial : AggregateRoot
{
    public string AuthorName { get; private set; } = "";
    public string Quote { get; private set; } = "";
    public int Rating { get; private set; }
    public bool IsActive { get; private set; } = true;

    private Testimonial() { }

    public Testimonial(string authorName, string quote, int rating) => Update(authorName, quote, rating, true);

    public void Update(string authorName, string quote, int rating, bool isActive)
    {
        AuthorName = Guard.NotEmpty(authorName, "Name", 100);
        Quote = Guard.NotEmpty(quote, "Quote", 1500);
        if (rating is < 1 or > 5) throw new DomainException("Rating must be between 1 and 5.");
        Rating = rating;
        IsActive = isActive;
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

/// <summary>A message sent from the Contact Us page or an "Inquiry" button.</summary>
public class Inquiry : AggregateRoot
{
    public string Name { get; private set; } = "";
    public string Email { get; private set; } = "";
    public string? Phone { get; private set; }
    public string? Subject { get; private set; }
    public string Message { get; private set; } = "";
    public bool IsResolved { get; private set; }
    public string? ResponseNote { get; private set; }

    private Inquiry() { }

    public Inquiry(string name, string email, string? phone, string? subject, string message)
    {
        Name = Guard.NotEmpty(name, "Name", 150);
        Email = Guard.NotEmpty(email, "Email", 200);
        if (!Email.Contains('@')) throw new DomainException("Please enter a valid email address.");
        Phone = Guard.Optional(phone, "Phone", 30);
        Subject = Guard.Optional(subject, "Subject", 200);
        Message = Guard.NotEmpty(message, "Message", 4000);
    }

    public void Resolve(string? note)
    {
        IsResolved = true;
        ResponseNote = Guard.Optional(note, "Note", 2000);
    }

    public void Reopen() => IsResolved = false;
}

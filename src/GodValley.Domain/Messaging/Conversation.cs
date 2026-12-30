using GodValley.Domain.Common;

namespace GodValley.Domain.Messaging;

/// <summary>
/// The one ongoing chat between a registered customer and the resort. Messages are kept for good and can't be edited or
/// deleted. All staff who may answer share it, so "read" means read by any of them.
/// </summary>
public class Conversation : AggregateRoot
{
    public string CustomerUserId { get; private set; } = "";
    /// <summary>Copied from the account so the list can be searched; brought up to date whenever the chat is used.</summary>
    public string CustomerName { get; private set; } = "";
    public string CustomerCode { get; private set; } = "";
    /// <summary>Null until the first message.</summary>
    public DateTime? LastMessageAtUtc { get; private set; }
    public string? LastMessagePreview { get; private set; }
    public bool LastFromCustomer { get; private set; }
    /// <summary>Everything the resort wrote up to this time was seen by the customer.</summary>
    public DateTime? CustomerReadAtUtc { get; private set; }
    /// <summary>Everything the customer wrote up to this time was seen by staff.</summary>
    public DateTime? StaffReadAtUtc { get; private set; }

    private Conversation() { }

    public Conversation(string customerUserId, string customerName, string customerCode)
    {
        CustomerUserId = Guard.NotEmpty(customerUserId, "Customer", 450);
        SetCustomer(customerName, customerCode);
    }

    public void SetCustomer(string name, string code)
    {
        CustomerName = Guard.NotEmpty(name, "Name", 200);
        CustomerCode = Guard.NotEmpty(code, "Customer code", 50);
    }

    /// <summary>Records the newest message for the list.</summary>
    public void Received(ChatMessage message)
    {
        LastMessageAtUtc = message.SentAtUtc;
        LastFromCustomer = message.FromCustomer;
        var text = message.Text?.ReplaceLineEndings(" ")
                   ?? (message.Attachments.Count == 1 ? message.Attachments[0].Kind == ChatFileKind.Video ? "Video" : "Photo" : $"{message.Attachments.Count} files");
        LastMessagePreview = text.Length <= 140 ? text : text[..139] + "…";
    }

    /// <summary>False when that side had already read up to there.</summary>
    public bool MarkRead(bool byCustomer, DateTime upToUtc)
    {
        if ((byCustomer ? CustomerReadAtUtc : StaffReadAtUtc) >= upToUtc) return false;
        if (byCustomer) CustomerReadAtUtc = upToUtc; else StaffReadAtUtc = upToUtc;
        return true;
    }
}

/// <summary>One message in a chat, with the person who wrote it.</summary>
public class ChatMessage : Entity
{
    public const int MaxLength = 4000;
    public const int MaxFiles = 5;

    private readonly List<ChatAttachment> attachments = [];

    public Guid ConversationId { get; private set; }
    public bool FromCustomer { get; private set; }
    public string SenderUserId { get; private set; } = "";
    public string SenderName { get; private set; } = "";
    public string? Text { get; private set; }
    public DateTime SentAtUtc { get; private set; }
    /// <summary>Set when this message is an inquiry of the customer that staff brought into the chat.</summary>
    public Guid? InquiryId { get; private set; }
    public IReadOnlyList<ChatAttachment> Attachments => attachments;

    private ChatMessage() { }

    public ChatMessage(Guid conversationId, bool fromCustomer, string senderUserId, string senderName, string? text, IEnumerable<ChatFile> files, DateTime nowUtc,
        Guid? inquiryId = null)
    {
        ConversationId = conversationId;
        FromCustomer = fromCustomer;
        SenderUserId = Guard.NotEmpty(senderUserId, "Sender", 450);
        SenderName = Guard.NotEmpty(senderName, "Sender", 200);
        // An inquiry can carry its subject on top of a message of the full length.
        Text = Guard.Optional(text, "Message", inquiryId is null ? MaxLength : MaxLength + 300);
        attachments.AddRange(files.Select((f, i) => new ChatAttachment(Id, f, i)));
        if (Text is null && attachments.Count == 0) throw new DomainException("Write a message or add a photo or video.");
        if (attachments.Count > MaxFiles) throw new DomainException($"You can send up to {MaxFiles} photos and videos at a time.");
        SentAtUtc = nowUtc;
        InquiryId = inquiryId;
    }
}

public enum ChatFileKind { Image = 0, Video = 1 }

/// <summary>A photo or video that was stored for a chat. <paramref name="Key"/> is its name in the private storage.</summary>
public sealed record ChatFile(string Key, string Name, ChatFileKind Kind, string ContentType, long Size);

public class ChatAttachment : Entity
{
    public Guid MessageId { get; private set; }
    public string Key { get; private set; } = "";
    public string Name { get; private set; } = "";
    public ChatFileKind Kind { get; private set; }
    public string ContentType { get; private set; } = "";
    public long Size { get; private set; }
    public int DisplayOrder { get; private set; }

    private ChatAttachment() { }

    internal ChatAttachment(Guid messageId, ChatFile file, int order)
    {
        MessageId = messageId;
        Key = Guard.NotEmpty(file.Key, "File", 100);
        Name = Guard.NotEmpty(file.Name, "File name", 200);
        Kind = file.Kind;
        ContentType = Guard.NotEmpty(file.ContentType, "File type", 100);
        Size = file.Size;
        DisplayOrder = order;
    }
}

using System.Text;
using GodValley.Application.Abstractions;
using GodValley.Application.Features.Messaging;
using GodValley.Domain.Common;
using GodValley.Domain.Messaging;
using Microsoft.Extensions.Options;

namespace GodValley.Infrastructure.Services;

public class ChatFileOptions
{
    /// <summary>Physical folder for photos and videos sent in chats. It must not be inside a folder the website serves.</summary>
    public string RootPath { get; set; } = "App_Data/chat";
}

/// <summary>Keeps chat files in a private folder. The type is read from the file itself, not from its name or what the browser says.</summary>
public class ChatFileStore(IOptions<ChatFileOptions> options) : IChatFileStore
{
    private const string OnlyThese = "Only photos (JPG, PNG, WEBP, GIF) and videos (MP4, MOV, WEBM) can be sent.";

    public async Task<ChatFile> SaveAsync(Stream content, string originalFileName, CancellationToken cancellationToken = default)
    {
        var head = new byte[16];
        var read = await content.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false, cancellationToken);
        var (kind, type, ext) = Detect(head.AsSpan(0, read)) ?? throw new DomainException(OnlyThese);
        var max = kind == ChatFileKind.Image ? ChatLimits.ImageBytes : ChatLimits.VideoBytes;

        Directory.CreateDirectory(options.Value.RootPath);
        var key = $"{Guid.CreateVersion7():N}{ext}";
        var path = Path.Combine(options.Value.RootPath, key);
        long size = read;
        try
        {
            await using var file = File.Create(path);
            await file.WriteAsync(head.AsMemory(0, read), cancellationToken);
            var buffer = new byte[81920];
            int n;
            while ((n = await content.ReadAsync(buffer, cancellationToken)) > 0)
            {
                size += n;
                if (size > max) throw new DomainException($"{(kind == ChatFileKind.Image ? "Photos" : "Videos")} must be smaller than {max / 1024 / 1024} MB.");
                await file.WriteAsync(buffer.AsMemory(0, n), cancellationToken);
            }
        }
        catch
        {
            File.Delete(path);
            throw;
        }
        var name = Path.GetFileName(originalFileName.Replace('\\', '/')).Trim();
        if (name.Length == 0) name = "file" + ext;
        return new ChatFile(key, name.Length <= 200 ? name : name[^200..], kind, type, size);
    }

    public string? PathOf(string key)
    {
        if (key != Path.GetFileName(key)) return null;
        var path = Path.GetFullPath(Path.Combine(options.Value.RootPath, key));
        return File.Exists(path) ? path : null;
    }

    public void Delete(string key)
    {
        if (PathOf(key) is { } path) File.Delete(path);
    }

    public static (ChatFileKind Kind, string ContentType, string Extension)? Detect(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return (ChatFileKind.Image, "image/jpeg", ".jpg");
        if (head.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A])) return (ChatFileKind.Image, "image/png", ".png");
        if (head.StartsWith("GIF87a"u8) || head.StartsWith("GIF89a"u8)) return (ChatFileKind.Image, "image/gif", ".gif");
        if (head.Length >= 12 && head.StartsWith("RIFF"u8) && head[8..12].SequenceEqual("WEBP"u8)) return (ChatFileKind.Image, "image/webp", ".webp");
        if (head.StartsWith((ReadOnlySpan<byte>)[0x1A, 0x45, 0xDF, 0xA3])) return (ChatFileKind.Video, "video/webm", ".webm");
        if (head.Length >= 12 && head[4..8].SequenceEqual("ftyp"u8))
        {
            var brand = Encoding.ASCII.GetString(head[8..12]).Trim();
            if (brand == "qt") return (ChatFileKind.Video, "video/quicktime", ".mov");
            // HEIC and AVIF photos use the same container as MP4, but most browsers can't show HEIC.
            if (brand.StartsWith("iso") || brand.StartsWith("mp4") || brand.StartsWith("avc") || brand.StartsWith("M4V") || brand.StartsWith("3gp") || brand.StartsWith("dash") || brand is "MSNV" or "mmp4")
                return (ChatFileKind.Video, "video/mp4", ".mp4");
        }
        return null;
    }
}

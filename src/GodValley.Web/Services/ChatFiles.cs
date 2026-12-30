using GodValley.Application.Abstractions;
using GodValley.Application.Features.Messaging;

namespace GodValley.Web.Services;

/// <summary>Hands out photos and videos from chats, only to that customer and to staff who may answer customers.</summary>
public static class ChatFiles
{
    public static void MapChatFiles(this IEndpointRouteBuilder app) =>
        app.MapGet("/chat-files/{id:guid}", async (Guid id, bool? download, ChatService chats, IChatFileStore store, HttpContext http) =>
        {
            if (await chats.FindFileAsync(id, http.RequestAborted) is not { } file || store.PathOf(file.Key) is not { } path) return Results.NotFound();
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.CacheControl = "private, max-age=3600";
            // Ranges let browsers, Safari above all, play a video without loading all of it.
            return Results.File(path, file.ContentType, download == true ? file.Name : null, enableRangeProcessing: true);
        }).RequireAuthorization();
}

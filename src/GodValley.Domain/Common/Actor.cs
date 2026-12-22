namespace GodValley.Domain.Common;

/// <summary>The person who performed an action, kept with the record so it still reads correctly if the login is renamed or removed.</summary>
public sealed record Actor(string? UserId, string Name);

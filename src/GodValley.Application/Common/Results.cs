namespace GodValley.Application.Common;

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int TotalCount, int Page, int PageSize)
{
    public int TotalPages => PageSize == 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);
    public bool HasPrevious => Page > 1;
    public bool HasNext => Page < TotalPages;
}

/// <summary>Thrown when a requested record does not exist.</summary>
public class NotFoundException(string what) : Exception($"{what} was not found.");

public static class QueryExtensions
{
    public static IQueryable<T> Page<T>(this IQueryable<T> query, int page, int pageSize) =>
        query.Skip((Math.Max(page, 1) - 1) * pageSize).Take(pageSize);
}

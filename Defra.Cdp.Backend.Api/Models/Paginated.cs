namespace Defra.Cdp.Backend.Api.Models;

public class Paginated<T>
{
    public Paginated(List<T> data, int page, int pageSize, int totalPages)
    {
        Data = data;
        Page = page;
        PageSize = pageSize;
        TotalPages = totalPages;
    }

    public List<T> Data { get; init; }
    public int Page { get; init; }
    public int PageSize { get; init; }
    public int TotalPages { get; init; }

    public void Deconstruct(out List<T> data, out int page, out int pageSize, out int totalPages)
    {
        data = Data;
        page = Page;
        pageSize = PageSize;
        totalPages = TotalPages;
    }
}

/// <summary>
/// Paging values as they arrive in the query string. Use the methods rather than the raw values: Mongo rejects a
/// negative skip and treats a limit of zero as "no limit".
/// </summary>
public record Pagination(int? Offset, int? Page, int? Size)
{
    public const int MaxSize = 500;

    // Keeps offset + size * page within an int
    private const int MaxOffset = 1_000_000_000;
    private const int MaxPage = 1_000_000;

    public int OffsetOrDefault() => Math.Clamp(Offset ?? 0, 0, MaxOffset);

    public int PageOrDefault(int defaultPage) => Math.Clamp(Page ?? defaultPage, 1, MaxPage);

    public int SizeOrDefault(int defaultSize) => Size is null or < 1 ? defaultSize : Math.Min(Size.Value, MaxSize);
}

using Defra.Cdp.Backend.Api.Models;

namespace Defra.Cdp.Backend.Api.Tests.Models;

public class PaginationTests
{
    [Theory]
    [InlineData(null, null, null, 0, 1, 50)]
    [InlineData(5, 2, 20, 5, 2, 20)]
    [InlineData(-5, 0, 0, 0, 1, 50)]
    [InlineData(-1, -1, -1, 0, 1, 50)]
    [InlineData(0, 1, 100_000, 0, 1, Pagination.MaxSize)]
    public void Limits_values_to_ones_mongo_accepts(int? offset, int? page, int? size,
        int expectedOffset, int expectedPage, int expectedSize)
    {
        var pagination = new Pagination(offset, page, size);

        Assert.Equal(expectedOffset, pagination.OffsetOrDefault());
        Assert.Equal(expectedPage, pagination.PageOrDefault(1));
        Assert.Equal(expectedSize, pagination.SizeOrDefault(50));
    }

    [Fact]
    public void Largest_values_do_not_overflow_the_skip()
    {
        var pagination = new Pagination(int.MaxValue, int.MaxValue, int.MaxValue);

        var skip = checked(pagination.OffsetOrDefault() +
                           pagination.SizeOrDefault(50) * (pagination.PageOrDefault(1) - 1));

        Assert.True(skip > 0);
    }
}

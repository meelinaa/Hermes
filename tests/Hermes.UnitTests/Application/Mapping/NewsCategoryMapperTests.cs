using Hermes.Application.Mapping;
using Hermes.Domain.Enums;
using Xunit;

namespace Hermes.UnitTests.Application.Mapping;

public sealed class NewsCategoryMapperTests
{
    [Theory]
    [InlineData(NewsCategory.Technology, "technology")]
    [InlineData(NewsCategory.Science, "science")]
    public void ToApiString_Should_ReturnLowercaseName(NewsCategory category, string expected) =>
        Assert.Equal(expected, NewsCategoryMapper.ToApiString(category));
}

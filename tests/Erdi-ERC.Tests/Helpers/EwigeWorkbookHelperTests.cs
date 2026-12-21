using Erdi_ERC.Helpers;
using Xunit;

namespace Erdi_ERC.Tests.Helpers;

public class EwigeWorkbookHelperTests
{
    [Fact]
    public void BuildSheetName_truncatesTo31Chars()
    {
        var result = EwigeWorkbookHelper.BuildSheetName(new string('A', 40));

        Assert.Equal(31, result.Length);
        Assert.Equal(new string('A', 31), result);
    }

    [Fact]
    public void BuildSheetName_removesInvalidSheetChars()
    {
        var result = EwigeWorkbookHelper.BuildSheetName("[Liga] 2026: /Fahrer?*\\");

        Assert.Equal("Liga 2026 Fahrer", result);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("[ ] * ? / \\ :")]
    public void BuildSheetName_emptyOrOnlyInvalidChars_returnsLiga(string input)
    {
        Assert.Equal("Liga", EwigeWorkbookHelper.BuildSheetName(input));
    }

    [Fact]
    public void BuildSheetName_trimsAndKeepsNormalNames()
    {
        Assert.Equal("Alt - Fahrer", EwigeWorkbookHelper.BuildSheetName("  Alt - Fahrer  "));
    }
}

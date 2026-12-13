using IskoCheck.Web.Services;

public class WindowDescriptionTextTests
{
    [Theory]
    [InlineData("Local 1201")]
    [InlineData("Direct 5335-1777 · Local 1658, 1659")]
    [InlineData("(02) 5335-1777 / 1658")]
    public void ForPublic_DropsPhoneOnlyDescriptions(string description)
    {
        Assert.Null(WindowDescriptionText.ForPublic(description));
    }

    [Fact]
    public void ForPublic_KeepsDescriptionAndRemovesContactSegments()
    {
        Assert.Equal(
            "Institute of Non-Traditional Study Program (NTSP) …",
            WindowDescriptionText.ForPublic("Institute of Non-Traditional Study Program (NTSP) … · Direct 5335-1758 · Local 3733"));
    }

    [Fact]
    public void ForPublic_LeavesPlainTextUnchanged()
    {
        Assert.Equal("Registrar window", WindowDescriptionText.ForPublic("Registrar window"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ForPublic_ReturnsNullForNullOrBlank(string? description)
    {
        Assert.Null(WindowDescriptionText.ForPublic(description));
    }

    [Fact]
    public void ForPublic_KeepsContactLabelEmbeddedInAWord()
    {
        Assert.Equal("Locality Office", WindowDescriptionText.ForPublic("Locality Office"));
    }
}

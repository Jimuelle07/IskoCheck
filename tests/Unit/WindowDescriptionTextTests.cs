using IskoCheck.Web.Services;

public class WindowDescriptionTextTests
{
    [TestCase("Local 1201")]
    [TestCase("Direct 5335-1777 · Local 1658, 1659")]
    [TestCase("(02) 5335-1777 / 1658")]
    public void ForPublic_DropsPhoneOnlyDescriptions(string description)
    {
        Assert.That(WindowDescriptionText.ForPublic(description), Is.Null);
    }

    [Test]
    public void ForPublic_KeepsDescriptionAndRemovesContactSegments()
    {
        Assert.That(WindowDescriptionText.ForPublic("Institute of Non-Traditional Study Program (NTSP) … · Direct 5335-1758 · Local 3733"), Is.EqualTo("Institute of Non-Traditional Study Program (NTSP) …"));
    }

    [Test]
    public void ForPublic_LeavesPlainTextUnchanged()
    {
        Assert.That(WindowDescriptionText.ForPublic("Registrar window"), Is.EqualTo("Registrar window"));
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    public void ForPublic_ReturnsNullForNullOrBlank(string? description)
    {
        Assert.That(WindowDescriptionText.ForPublic(description), Is.Null);
    }

    [Test]
    public void ForPublic_KeepsContactLabelEmbeddedInAWord()
    {
        Assert.That(WindowDescriptionText.ForPublic("Locality Office"), Is.EqualTo("Locality Office"));
    }
}

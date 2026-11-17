namespace IskoCheck.Tests;

public class CiFailProbe
{
    [Fact]
    public void CiMustFail() => Assert.Fail("Deliberate failure to prove CI runs tests (#13)");
}

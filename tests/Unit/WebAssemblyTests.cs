public class WebAssemblyTests
{
    [Test]
    public void Program_type_is_visible_to_test_project()
        => Assert.That(typeof(Program).Assembly.GetName().Name, Is.EqualTo("IskoCheck.Web"));
}
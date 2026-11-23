public class WebAssemblyTests
{
    [Fact]
    public void Program_type_is_visible_to_test_project()
        => Assert.Equal("IskoCheck.Web", typeof(Program).Assembly.GetName().Name);
}CancellationToken:
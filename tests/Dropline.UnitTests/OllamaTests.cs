using Xunit;

public class OllamaTests
{
    [Fact]
    public void ExtractsLiteralName() =>
        Assert.Equal("Ridge", OllamaSearch.Validate("Show Ridge shoes", """{"query":"Ridge"}"""));

    [Theory]
    [InlineData("""{"query":"Ridge","checkout":true}""")]
    [InlineData("""{"query":"Ridge","query":"Ridge"}""")]
    [InlineData("""{"query":"Other"}""")]
    [InlineData("""{"query":" "}""")]
    [InlineData("""{"query":123}""")]
    public void RejectsUnexpectedPlans(string plan) =>
        Assert.Throws<InvalidDataException>(() => OllamaSearch.Validate("Show Ridge shoes", plan));
}

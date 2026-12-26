using Xygnal.Application.Products;

namespace Xygnal.Tests;

public class PlatformTests
{
    [Theory]
    [InlineData("http://example.org")]
    [InlineData("https://sensitive@example.org")]
    [InlineData("https://127.0.0.1/")]
    [InlineData("javascript:alert(1)")]
    public void Only_public_https_product_destinations_are_supported(string url)
    {
        var command = new CreateProductCommand(TestDb.Owner(), new("Studio", "Teachers", "Reporting", "Create a report", url));
        Assert.Equal("Input.Url", Assert.Single(new CreateProductCommandValidator().Validate(command).Errors).PropertyName);
    }
}

using FluentAssertions;
using UrlShortener.Core.Shared.Utilities;

namespace UrlShortener.Tests.Shared.Utilities;

public class UrlNormalizerTests
{
    [Theory]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("https://example.com/", "https://example.com/")]
    [InlineData("https://EXAMPLE.COM", "https://example.com/")]
    [InlineData("https://Example.Com", "https://example.com/")]
    public void TryNormalize_ShouldNormalizeHostToLowercase(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("http://example.com:80", "http://example.com/")]
    [InlineData("http://example.com:80/path", "http://example.com/path")]
    [InlineData("https://example.com:443", "https://example.com/")]
    [InlineData("https://example.com:443/path", "https://example.com/path")]
    public void TryNormalize_ShouldRemoveDefaultPorts(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("http://example.com:8080", "http://example.com:8080/")]
    [InlineData("https://example.com:8443", "https://example.com:8443/")]
    [InlineData("https://example.com:3000/path", "https://example.com:3000/path")]
    public void TryNormalize_ShouldKeepNonDefaultPorts(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("https://example.com/path/", "https://example.com/path")]
    [InlineData("https://example.com/path/subpath/", "https://example.com/path/subpath")]
    [InlineData("https://example.com/", "https://example.com/")]
    [InlineData("https://example.com/path", "https://example.com/path")]
    public void TryNormalize_ShouldRemoveTrailingSlashFromPath(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("https://example.com//path", "https://example.com/path")]
    [InlineData("https://example.com///path", "https://example.com/path")]
    [InlineData("https://example.com/path//subpath", "https://example.com/path/subpath")]
    [InlineData("https://example.com//path//subpath//", "https://example.com/path/subpath")]
    public void TryNormalize_ShouldRemoveConsecutiveSlashesInPath(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("https://example.com?b=2&a=1", "https://example.com/?a=1&b=2")]
    [InlineData("https://example.com?z=3&a=1&m=2", "https://example.com/?a=1&m=2&z=3")]
    [InlineData("https://example.com/path?b=2&a=1", "https://example.com/path?a=1&b=2")]
    public void TryNormalize_ShouldSortQueryParameters(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("https://example.com#fragment", "https://example.com/")]
    [InlineData("https://example.com/path#section", "https://example.com/path")]
    [InlineData("https://example.com/path?query=1#fragment", "https://example.com/path?query=1")]
    public void TryNormalize_ShouldRemoveFragment(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("not a url")]
    [InlineData("just-text")]
    [InlineData("ftp://example.com")] // Relative URL for FTP
    [InlineData("")]
    [InlineData("   ")]
    public void TryNormalize_WithInvalidUrl_ShouldReturnFalseAndError(string input)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeFalse();
        normalized.Should().BeEmpty();
        error.Should().Be("invalid URL");
    }

    [Theory]
    [InlineData("https://example.com/hello world", "https://example.com/hello%20world")]
    [InlineData("https://example.com?name=John Doe", "https://example.com/?name=John%20Doe")]
    public void TryNormalize_ShouldEncodeSpecialCharacters(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Fact]
    public void TryNormalize_WithComplexUrl_ShouldNormalizeAllComponents()
    {
        // Arrange
        var input = "HTTPS://EXAMPLE.COM:443//PATH//SUBPATH/?z=3&a=1&b=2#fragment";
        var expected = "https://example.com/PATH/SUBPATH?a=1&b=2&z=3";

        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("https://example.com/path", "https://example.com/path")]
    [InlineData("https://EXAMPLE.com/path", "https://example.com/path")]
    public void TryNormalize_ShouldBeIdempotent(string input, string expected)
    {
        // Act - First normalization
        var success1 = UrlNormalizer.TryNormalize(input, out var normalized1, out _);

        // Act - Second normalization
        var success2 = UrlNormalizer.TryNormalize(normalized1, out var normalized2, out _);

        // Assert
        success1.Should().BeTrue();
        success2.Should().BeTrue();
        normalized1.Should().Be(expected);
        normalized2.Should().Be(expected);
        normalized1.Should().Be(normalized2, "normalization should be idempotent");
    }

    [Fact]
    public void TryNormalize_WithMultipleQueryParametersWithSameKey_ShouldPreserveAll()
    {
        // Arrange
        var input = "https://example.com?tag=red&tag=blue&tag=green";

        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Contain("tag=red");
        normalized.Should().Contain("tag=blue");
        normalized.Should().Contain("tag=green");
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("https://example.com/", "https://example.com/")]
    [InlineData("https://example.com/path", "https://example.com/path")]
    public void TryNormalize_RootPath_ShouldRemainAsSlash(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Fact]
    public void TryNormalize_ShouldProduceSameOutputForEquivalentUrls()
    {
        // Arrange
        var urls = new[]
        {
            "https://EXAMPLE.com:443/path/",
            "https://example.com/path",
            "HTTPS://example.COM//path/",
            "https://example.com:443//path//"
        };

        var normalizedUrls = new List<string>();

        // Act
        foreach (var url in urls)
        {
            var success = UrlNormalizer.TryNormalize(url, out var normalized, out _);
            success.Should().BeTrue();
            normalizedUrls.Add(normalized);
        }

        // Assert
        normalizedUrls.Should().OnlyContain(url => url == normalizedUrls[0],
            "all equivalent URLs should normalize to the same value");
    }

    [Theory]
    [InlineData("https://sub.example.com", "https://sub.example.com/")]
    [InlineData("https://api.v2.example.com/endpoint", "https://api.v2.example.com/endpoint")]
    public void TryNormalize_WithSubdomains_ShouldNormalizeCorrectly(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }

    [Theory]
    [InlineData("https://example.com?", "https://example.com/")]
    [InlineData("https://example.com/path?", "https://example.com/path")]
    public void TryNormalize_WithEmptyQueryString_ShouldRemoveQuestionMark(string input, string expected)
    {
        // Act
        var success = UrlNormalizer.TryNormalize(input, out var normalized, out var error);

        // Assert
        success.Should().BeTrue();
        normalized.Should().Be(expected);
        error.Should().BeNull();
    }
}

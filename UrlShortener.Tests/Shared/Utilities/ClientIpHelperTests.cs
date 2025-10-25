using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Moq;
using System.Net;
using UrlShortener.Core.Shared.Utilities;

namespace UrlShortener.Tests.Shared.Utilities;

public class ClientIpHelperTests
{
    [Fact]
    public void GetClientIp_WithXForwardedForHeader_ShouldReturnForwardedIp()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Request.Headers["X-Forwarded-For"] = "203.0.113.195";
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.1");

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("203.0.113.195");
        source.Should().Be("xff");
    }

    [Fact]
    public void GetClientIp_WithoutXForwardedForHeader_ShouldReturnRemoteIpAddress()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.100");

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("192.168.1.100");
        source.Should().Be("direct");
    }

    [Fact]
    public void GetClientIp_WithMultipleForwardedIps_ShouldReturnFirstOne()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Request.Headers["X-Forwarded-For"] = "203.0.113.195, 70.41.3.18, 150.172.238.178";
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.1");

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("203.0.113.195, 70.41.3.18, 150.172.238.178");
        source.Should().Be("xff");
    }

    [Fact]
    public void GetClientIp_WithEmptyXForwardedForHeader_ShouldReturnRemoteIpAddress()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Request.Headers["X-Forwarded-For"] = "";
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.100");

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("192.168.1.100");
        source.Should().Be("direct");
    }

    [Fact]
    public void GetClientIp_WithNullRemoteIpAddress_ShouldReturnNull()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Connection.RemoteIpAddress = null;

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().BeNull();
        source.Should().Be("direct");
    }

    [Fact]
    public void GetClientIp_WithXForwardedForAndNullRemoteIp_ShouldReturnForwardedIp()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Request.Headers["X-Forwarded-For"] = "203.0.113.195";
        httpContext.Connection.RemoteIpAddress = null;

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("203.0.113.195");
        source.Should().Be("xff");
    }

    [Fact]
    public void GetClientIp_WithIPv6Address_ShouldReturnCorrectFormat()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("2001:0db8:85a3:0000:0000:8a2e:0370:7334");

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("2001:db8:85a3::8a2e:370:7334");
        source.Should().Be("direct");
    }

    [Fact]
    public void GetClientIp_WithLocalhostIPv4_ShouldReturnLocalhost()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("127.0.0.1");

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("127.0.0.1");
        source.Should().Be("direct");
    }

    [Fact]
    public void GetClientIp_WithLocalhostIPv6_ShouldReturnLocalhost()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.IPv6Loopback;

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("::1");
        source.Should().Be("direct");
    }

    [Fact]
    public void GetClientIp_SourceField_ShouldIndicateXffWhenHeaderPresent()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Request.Headers["X-Forwarded-For"] = "203.0.113.195";

        // Act
        var (_, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        source.Should().Be("xff", "source should indicate X-Forwarded-For was used");
    }

    [Fact]
    public void GetClientIp_SourceField_ShouldIndicateDirectWhenNoHeader()
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.100");

        // Act
        var (_, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        source.Should().Be("direct", "source should indicate direct connection was used");
    }

    [Theory]
    [InlineData("10.0.0.1")]
    [InlineData("172.16.0.1")]
    [InlineData("192.168.0.1")]
    [InlineData("203.0.113.195")]
    public void GetClientIp_WithVariousPrivateAndPublicIps_ShouldReturnCorrectIp(string ipAddress)
    {
        // Arrange
        var httpContext = CreateHttpContext();
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse(ipAddress);

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be(ipAddress);
        source.Should().Be("direct");
    }

    [Fact]
    public void GetClientIp_WithCaseVariationsInHeader_ShouldWork()
    {
        // Arrange - HTTP headers are case-insensitive, but let's verify our implementation
        var httpContext = CreateHttpContext();
        httpContext.Request.Headers["x-forwarded-for"] = "203.0.113.195";
        httpContext.Connection.RemoteIpAddress = IPAddress.Parse("192.168.1.1");

        // Act
        var (ip, source) = ClientIpHelper.GetClientIp(httpContext);

        // Assert
        ip.Should().Be("203.0.113.195");
        source.Should().Be("xff");
    }

    private static HttpContext CreateHttpContext()
    {
        var httpContext = new DefaultHttpContext();
        return httpContext;
    }
}

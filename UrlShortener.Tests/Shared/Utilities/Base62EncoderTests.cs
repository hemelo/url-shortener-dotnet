using FluentAssertions;
using UrlShortener.Core.Shared.Utilities;

namespace UrlShortener.Tests.Shared.Utilities;

public class Base62EncoderTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(1, "1")]
    [InlineData(9, "9")]
    [InlineData(10, "A")]
    [InlineData(35, "Z")]
    [InlineData(36, "a")]
    [InlineData(61, "z")]
    [InlineData(62, "10")]
    [InlineData(123, "1Z")]
    [InlineData(1000, "G8")]
    [InlineData(3844, "100")]
    [InlineData(999999, "4c91")]
    [InlineData(1000000, "4c92")]
    [InlineData(3521614606207, "zzzzzz")]
    public void Encode_ShouldReturnCorrectBase62String(long input, string expected)
    {
        // Act
        var result = Base62Encoder.Encode(input);

        // Assert
        result.Should().Be(expected);
    }

    [Fact]
    public void Encode_WithNegativeValue_ShouldThrowArgumentOutOfRangeException()
    {
        // Arrange
        var negativeValue = -1;

        // Act
        Action act = () => Base62Encoder.Encode(negativeValue);

        // Assert
        act.Should().Throw<ArgumentOutOfRangeException>()
            .WithParameterName("value");
    }

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(10000000000)]
    [InlineData(987654321)]
    public void Encode_WithLargeValues_ShouldNotThrow(long input)
    {
        // Act
        Action act = () => Base62Encoder.Encode(input);

        // Assert
        act.Should().NotThrow();
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("1", true)]
    [InlineData("9", true)]
    [InlineData("A", true)]
    [InlineData("Z", true)]
    [InlineData("a", true)]
    [InlineData("z", true)]
    [InlineData("0123456789", true)]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz", true)]
    [InlineData("abc123XYZ", true)]
    public void IsValid_WithValidBase62Strings_ShouldReturnTrue(string input, bool expected)
    {
        // Act
        var result = Base62Encoder.IsValid(input);

        // Assert
        result.Should().Be(expected);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("@", false)]
    [InlineData("!", false)]
    [InlineData("#", false)]
    [InlineData("abc-123", false)]
    [InlineData("abc_123", false)]
    [InlineData("abc 123", false)]
    [InlineData("abc+123", false)]
    [InlineData("abc/123", false)]
    [InlineData("abc=123", false)]
    public void IsValid_WithInvalidCharacters_ShouldReturnFalse(string input, bool expected)
    {
        // Act
        var result = Base62Encoder.IsValid(input);

        // Assert
        result.Should().Be(expected);
    }

    [Fact]
    public void IsValid_WithMixedValidAndInvalidCharacters_ShouldReturnFalse()
    {
        // Arrange
        var invalidStrings = new[] { "abc123!", "test@test", "hello world", "test-123" };

        foreach (var invalidString in invalidStrings)
        {
            // Act
            var result = Base62Encoder.IsValid(invalidString);

            // Assert
            result.Should().BeFalse($"'{invalidString}' contains invalid characters");
        }
    }

    [Fact]
    public void Encode_ShouldProduceUniqueValuesForDifferentInputs()
    {
        // Arrange
        var inputs = Enumerable.Range(0, 1000).Select(i => (long)i);
        var results = new HashSet<string>();

        // Act
        foreach (var input in inputs)
        {
            var encoded = Base62Encoder.Encode(input);
            results.Add(encoded);
        }

        // Assert
        results.Should().HaveCount(1000, "each input should produce a unique encoded value");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(62)]
    [InlineData(999)]
    [InlineData(999999)]
    public void Encode_ResultShouldBeValid(long input)
    {
        // Act
        var encoded = Base62Encoder.Encode(input);

        // Assert
        Base62Encoder.IsValid(encoded).Should().BeTrue(
            $"encoded value '{encoded}' should be a valid Base62 string");
    }

    [Fact]
    public void Encode_Zero_ShouldReturnSingleZero()
    {
        // Act
        var result = Base62Encoder.Encode(0);

        // Assert
        result.Should().Be("0");
        result.Should().HaveLength(1);
    }

    [Fact]
    public void Encode_Sequential_ShouldMaintainOrder()
    {
        // Arrange & Act
        var results = new List<(long value, string encoded, int length)>();
        for (long i = 0; i < 100; i++)
        {
            var encoded = Base62Encoder.Encode(i);
            results.Add((i, encoded, encoded.Length));
        }

        // Assert - length should increase at predictable points
        results.Where(r => r.value < 62).Should().AllSatisfy(r =>
            r.length.Should().Be(1, "values 0-61 should encode to single character"));

        results.Where(r => r.value >= 62).Should().AllSatisfy(r =>
            r.length.Should().BeGreaterThan(1, "values >= 62 should encode to multiple characters"));
    }
}

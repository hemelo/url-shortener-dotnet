namespace UrlShortener.Core.Domain.Entities;

public class UrlEntity
{
    public long Id { get; set; }
    public string HashValue { get; set; } = default!;
    public string LongUrl { get; set; } = default!;
    public string LongUrlNorm { get; set; } = default!;
    public DateTimeOffset CreatedAt { get; set; }
    public string? CreatedBy { get; set; }
    public long ClickCount { get; set; }
}

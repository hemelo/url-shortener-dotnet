namespace UrlShortener.Messaging.Contracts.Attributes;

/// <summary>
/// Defines routing metadata for event publishing.
/// Allows each event type to specify its exchange and routing key pattern.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class EventRoutingAttribute : Attribute
{
    /// <summary>
    /// The exchange name to publish to. If null, uses default exchange from configuration.
    /// </summary>
    public string? Exchange { get; set; }

    /// <summary>
    /// The routing key pattern. Supports placeholders:
    /// - {EventType} - replaced with event type name
    /// - {eventType} - replaced with lowercase event type name
    /// Example: "url.{eventType}" -> "url.urlclickedevent"
    /// </summary>
    public required string RoutingKey { get; set; }

    /// <summary>
    /// Optional description for documentation purposes
    /// </summary>
    public string? Description { get; set; }

    public EventRoutingAttribute(string routingKey)
    {
        RoutingKey = routingKey;
    }
}

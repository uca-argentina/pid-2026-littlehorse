namespace DrinkIt.Domain.Orders;

/// <summary>
/// One client authorizes other to take the order
/// </summary>
public sealed record OrderAuthorized : IBoardChanged
{
    public OrderAuthorized(Guid venueId, Guid? kdsId, TrackingToken trackingToken)
    {
        VenueId = venueId;
        KdsId = kdsId;
        TrackingToken = trackingToken;
    }

    public Guid VenueId { get; }

    public Guid? KdsId { get; }

    public TrackingToken TrackingToken { get; }
}

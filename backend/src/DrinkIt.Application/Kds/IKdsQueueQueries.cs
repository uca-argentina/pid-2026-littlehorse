using DrinkIt.Domain.Orders;

namespace DrinkIt.Application.Kds;

/// <summary>One drink on a queued order, as the bar's tablet draws it.</summary>
public sealed record KdsQueueOrderItem(string ProductName, int Quantity, string? Note, IReadOnlyList<KdsQueueOrderItemPart>? Parts = null, bool IsReward = false)
{
    /// <summary>What one unit is made of when it is a combo (US-53), as it was frozen in the order.</summary>
    public IReadOnlyList<KdsQueueOrderItemPart> Components => Parts ?? [];
}

/// <summary>One product of a combo on a card of the board, and how many go in one combo.</summary>
public sealed record KdsQueueOrderItemPart(string ProductName, int Quantity);

/// <summary>
/// One order on the KDS board (US-15): everything the bar needs to decide what
/// to make next, without opening anything else.
/// </summary>
/// <remarks>
/// <see cref="IsForTable"/> is not a stored delivery type — <see cref="Order"/>
/// has none. It is read straight off the payment method: a VIP balance means a
/// table, cash and digital both mean the bar, whichever moment the money
/// actually changed hands (<see cref="PaymentMethods.IsForTable"/>).
/// </remarks>
public sealed record KdsQueueOrder(
    string Code,
    string CustomerName,
    OrderStatus Status,
    DateTimeOffset PaidAt,
    DateTimeOffset? LastModifiedAt,
    bool IsForTable,
    IReadOnlyList<KdsQueueOrderItem> OrderItems,
    int? TableNumber = null,
    bool IsAuthorized = false);

/// <summary>
/// The bar's queue: every order still on its way to this bar, oldest paid
/// first (US-15). Another bar's orders are not on it (US-36).
/// </summary>
/// <remarks>
/// A query and not a repository, per CLAUDE.md: nothing here changes anything,
/// so it goes straight to EF Core with a projection. It takes no venue and no
/// bar — the station's own token resolved both before this ran; a parameter
/// here would be a second way to ask for somebody else's queue that the token
/// did not close off.
/// </remarks>
public interface IKdsQueueQueries
{
    Task<IReadOnlyList<KdsQueueOrder>> GetQueueAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The name of the bar this tablet is (US-36), as it goes by now: its
    /// display name, or its username when it has none. Asked with the queue,
    /// so a rename reaches a tablet that signed in before it.
    /// </summary>
    Task<string> GetStationNameAsync(CancellationToken cancellationToken);
}

using DrinkIt.Application.Common;
using DrinkIt.Application.Orders;
using DrinkIt.Domain.Orders;

namespace DrinkIt.Application.Kds;

/// <summary>An order is authorized.</summary>
public sealed class AuthorizeHandler(IOrderRepository orders, ICurrentStaffUser kds)
{
    public Task<Result<OrderStatus>> HandleAsync(string code, CancellationToken cancellationToken) =>
        KdsOrderMove.ApplyAsync(orders, kds, code, order => order.Authorize(), cancellationToken);
}

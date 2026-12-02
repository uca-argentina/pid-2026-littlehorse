using DrinkIt.Domain.Orders;
using DrinkIt.Domain.StampCards;
using DrinkIt.Domain.Tables;
using DrinkIt.Domain.Venues;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace DrinkIt.Infrastructure.Persistence.Configurations;

internal sealed class OrderConfiguration : IEntityTypeConfiguration<Order>
{
    /// <summary>
    /// A display name (40) or, without one, a username: whichever is longer fits.
    /// </summary>
    private const int WaiterNameMaxLength = 64;

    /// <summary>
    /// The column that tells one attempt at the same order from another. A
    /// shadow property because it is how the request arrived and not something
    /// true about the drinks: the domain never sees it. See IOrderRepository.
    /// </summary>
    public const string IdempotencyKey = "IdempotencyKey";

    /// <summary>The concurrency token: see its configuration below.</summary>
    public const string Version = "Version";

    public void Configure(EntityTypeBuilder<Order> builder)
    {
        builder.ToTable("Orders");
        // Full audit since 2026-09-28: the last change's moment is each board
        // column's clock, and its author says which station moved the order.
        builder.HasAuditColumns();
        builder.HasKey(order => order.Id);

        builder.Property(order => order.CustomerName).HasMaxLength(Order.CustomerNameMaxLength).IsRequired();
        builder.Property(order => order.Status).IsRequired();
        // Null on the orders from before nights existed (US-35). No foreign key,
        // as with OrderItem.ProductId: nights are never deleted, and the
        // metrics read orders by it.
        builder.Property(order => order.NightId);
        // The bar it goes to, chosen when it is paid (US-36). Null while it
        // waits for cash and on orders from before bars kept stock; no foreign
        // key, for the same reason as the night.
        builder.Property(order => order.KdsId);

        // US-58: the card it counts for. Null on every order from before cards
        // and on any placed while the card was off. Stamps are derived from it.
        builder.Property(order => order.StampCardId);
        builder.HasOne<StampCard>().WithMany().HasForeignKey(order => order.StampCardId).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(order => order.StampCardId);

        // US-41: the VIP table it is carried to. Tables are never deleted, only
        // put away, so the foreign key always has a row to point at.
        builder.Property(order => order.TableId);
        builder.Property(order => order.TableNumber);
        builder.Property(order => order.BalanceAmount).HasPrecision(10, 2);
        builder.HasOne<Table>().WithMany().HasForeignKey(order => order.TableId).OnDelete(DeleteBehavior.Restrict);
        builder.Property(order => order.PaidAt);
        builder.Property(order => order.Method);
        // For the metrics of US-47; null on every order from before US-36.
        builder.Property(order => order.PreparationStartedAt);
        builder.Property(order => order.IsAuthorized).IsRequired();
        builder.Property(order => order.ReadyAt);
        builder.Property(order => order.DeliveredAt);

        // US-43: the waiter carrying a table's order. The name is kept as it was
        // when they took it, like TableNumber: the others read it, for good.
        builder.Property(order => order.WaiterId);
        builder.Property(order => order.WaiterName).HasMaxLength(WaiterNameMaxLength);
        builder.Property(order => order.TakenAt);
        // Same length as a username: it is one (US-26).
        builder.Property(order => order.CollectedBy).HasMaxLength(50);

        // SQL Server bumps it on every write, and EF puts it in the WHERE of
        // every UPDATE: a save of an order somebody else saved meanwhile
        // matches no row and is refused instead of overwriting theirs. A
        // shadow property because the domain has no business knowing it.
        builder.Property<byte[]>(Version).IsRowVersion();

        // Stored as the six characters the customer reads, not as two columns:
        // it is one thing, and every query looks it up whole.
        builder.Property(order => order.Code)
            .HasConversion(code => code.Value, value => OrderCode.Parse(value))
            .HasMaxLength(6)
            .IsRequired();

        builder.Property<string>(IdempotencyKey).HasMaxLength(100).IsRequired();

        // The secret half of the tracking link. The customer's screen still
        // looks up by code and compares this afterwards; the bar's scan (US-20)
        // is what looks up by it alone, since the QR carries nothing else.
        builder.Property(order => order.TrackingToken)
            .HasConversion(token => token.Value, value => TrackingToken.Parse(value))
            .HasMaxLength(TrackingToken.Length)
            .IsRequired();

        // All composite with VenueId: codes run per venue, and so do the keys.
        // Two venues can hand out K-4821 the same night without meeting. The
        // token's is unique so that a scan hands over one order and never has
        // to pick between two.
        builder.HasIndex(order => new { order.VenueId, order.Code }).IsUnique();
        builder.HasIndex(IdempotencyKey, nameof(Order.VenueId)).IsUnique();
        builder.HasIndex(order => new { order.VenueId, order.TrackingToken }).IsUnique();
        // Every metric of a night (US-47 to US-49) starts by reading its orders.
        builder.HasIndex(order => new { order.VenueId, order.NightId });
        // "Less work" when choosing a bar: its orders waiting or being prepared.
        builder.HasIndex(order => new { order.VenueId, order.KdsId, order.Status });
        // The till's "cobros de tu turno": one cashier's collections, by time.
        builder.HasIndex(order => new { order.VenueId, order.CollectedBy, order.PaidAt });

        // Derived, never stored: both can only disagree with what they are
        // derived from.
        builder.Ignore(order => order.Total);
        builder.Ignore(order => order.IsFinished);
        builder.Ignore(order => order.Savings);

        // The lines are the order's own and reachable only through it, which is
        // what makes this an aggregate: they load with it and die with it.
        builder.HasMany(order => order.Items)
            .WithOne()
            .HasForeignKey("OrderId")
            .OnDelete(DeleteBehavior.Cascade);

        builder.Navigation(order => order.Items)
            .HasField("_items")
            .UsePropertyAccessMode(Microsoft.EntityFrameworkCore.PropertyAccessMode.Field);

        builder.HasOne<Venue>()
            .WithMany()
            .HasForeignKey(order => order.VenueId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

internal sealed class OrderItemConfiguration : IEntityTypeConfiguration<OrderItem>
{
    public void Configure(EntityTypeBuilder<OrderItem> builder)
    {
        builder.ToTable("OrderItems");
        builder.HasKey(item => item.Id);

        builder.Property(item => item.ProductId).IsRequired();

        // Copied in rather than read back through ProductId: a ticket has to
        // say what was charged the night it was charged, and the menu moves.
        builder.Property(item => item.ProductName).HasMaxLength(Domain.Menu.Product.NameMaxLength).IsRequired();
        builder.Property(item => item.UnitPrice).HasPrecision(10, 2).IsRequired();
        builder.Property(item => item.Quantity).IsRequired();
        builder.Property(item => item.Note).HasMaxLength(OrderItem.NoteMaxLength);

        // US-55: the list price and the promotion that lowered UnitPrice. Null
        // on every order from before promotions and on any without one.
        builder.Property(item => item.RegularPrice).HasPrecision(10, 2);
        builder.Property(item => item.PromotionName).HasMaxLength(Domain.Promotions.Promotion.NameMaxLength);

        // US-59: what a reward line cost in stamps; zero on every other line.
        builder.Property(item => item.StampsSpent).IsRequired();
        builder.Ignore(item => item.IsReward);

        builder.Ignore(item => item.Total);
        builder.Ignore(item => item.Saved);

        // US-51: what a combo was made of when it was confirmed. They load
        // with the item and die with it; no foreign key to the product, as with
        // the item's own ProductId.
        builder.OwnsMany(item => item.Components, component =>
        {
            component.ToTable("OrderItemComponents");
            component.WithOwner().HasForeignKey("OrderItemId");
            component.Property<Guid>("OrderItemId");
            component.HasKey("OrderItemId", nameof(OrderItemComponent.ProductId));
            component.Property(part => part.ProductName).HasMaxLength(Domain.Menu.Product.NameMaxLength).IsRequired();
            component.Property(part => part.Quantity).IsRequired();
        });

        builder.Navigation(item => item.Components)
            .HasField("_components")
            .UsePropertyAccessMode(Microsoft.EntityFrameworkCore.PropertyAccessMode.Field);
    }
}

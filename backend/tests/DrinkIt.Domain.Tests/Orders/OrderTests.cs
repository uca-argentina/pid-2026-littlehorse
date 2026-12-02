using DrinkIt.Domain.Common;
using DrinkIt.Domain.Orders;

namespace DrinkIt.Domain.Tests.Orders;

public class OrderTests
{
    private static readonly Guid AVenue = Guid.CreateVersion7();

    private static readonly Guid ANight = Guid.CreateVersion7();

    private static readonly Guid MainBar = Guid.CreateVersion7();

    private static readonly Guid GinTonic = Guid.CreateVersion7();

    private static readonly Guid Fernet = Guid.CreateVersion7();

    private static NewOrderItem AGinTonic(int quantity = 1, string? note = null) =>
        new(GinTonic, "Gin Tonic", 4500m, quantity, note);

    private static NewOrderItem AFernet(int quantity = 1) =>
        new(Fernet, "Fernet con Coca", 4000m, quantity, null);

    private static Order AnOrder(params NewOrderItem[] items) =>
        Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4821"), items.Length == 0 ? [AGinTonic()] : items);

    [Fact]
    public void Place_WhenValid_StartsAsACartThatNobodyHasPaid()
    {
        Order order = AnOrder(AGinTonic(2), AFernet());

        Assert.NotEqual(Guid.Empty, order.Id);
        Assert.Equal(AVenue, order.VenueId);
        Assert.Equal("María Quadro", order.CustomerName);
        Assert.Equal("K-4821", order.Code.Value);
        Assert.Equal(OrderStatus.Cart, order.Status);
        Assert.Null(order.PaidAt);
        Assert.Equal(2, order.Items.Count);
    }

    // US-12: the order is born with the secret that lets whoever placed it
    // watch it, because there is no account to prove it belongs to them.
    [Fact]
    public void Place_Always_GivesTheOrderATokenOfItsOwn()
    {
        Order one = AnOrder();
        Order another = AnOrder();

        Assert.Equal(TrackingToken.Length, one.TrackingToken.Value.Length);
        Assert.NotEqual(one.TrackingToken.Value, another.TrackingToken.Value);
    }

    /// <summary>
    /// A finished order is one nobody is waiting on any more, so its link stops
    /// working: the one left in a browser's history on a shared phone stops
    /// being a way in the moment the drinks are handed over.
    /// </summary>
    [Fact]
    public void IsFinished_WhenTheOrderIsStillGoing_IsFalse()
    {
        Order order = AnOrder();

        Assert.False(order.IsFinished);

        order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);
        order.Enqueue(MainBar);

        Assert.False(order.IsFinished);
    }

    [Theory]
    [InlineData(OrderStatus.Delivered)]
    [InlineData(OrderStatus.Canceled)]
    public void IsFinished_WhenNobodyIsWaitingOnItAnyMore_IsTrue(OrderStatus status)
    {
        Assert.True(status.IsFinished());
    }

    [Theory]
    [InlineData(OrderStatus.Cart)]
    [InlineData(OrderStatus.AwaitingPayment)]
    [InlineData(OrderStatus.Paid)]
    [InlineData(OrderStatus.Queued)]
    [InlineData(OrderStatus.InPreparation)]
    [InlineData(OrderStatus.Ready)]
    public void IsFinished_WhenItIsStillOnItsWay_IsFalse(OrderStatus status)
    {
        Assert.False(status.IsFinished());
    }

    // What the bar charges is the sum it can recompute from the lines: a total
    // stored apart from them is a total that can disagree with them.
    [Fact]
    public void Total_Always_AddsUpEveryLine()
    {
        Order order = AnOrder(AGinTonic(2), AFernet());

        Assert.Equal(13000m, order.Total);
    }

    [Fact]
    public void Place_WhenTheNoteIsWritten_KeepsItOnItsOwnLine()
    {
        Order order = AnOrder(AGinTonic(note: "sin hielo"), AFernet());

        Assert.Equal("sin hielo", order.Items.Single(item => item.ProductId == GinTonic).Note);
        Assert.Null(order.Items.Single(item => item.ProductId == Fernet).Note);
    }

    // US-35, criterion 2: every new order belongs to the night it was placed in.
    [Fact]
    public void Place_WhenValid_KeepsTheNightItWasPlacedIn()
    {
        Assert.Equal(ANight, AnOrder().NightId);
    }

    // US-36: the bar is chosen when the order is paid, not when it is placed,
    // so a cash order waiting at the till holds no bar.
    [Fact]
    public void Place_WhenValid_GoesToNoBarYet()
    {
        Assert.Null(AnOrder().KdsId);
    }

    // The handler only places an order inside a night; one without it is a bug.
    [Fact]
    public void Place_WhenNightIdIsEmpty_ThrowsNightRequired()
    {
        DomainException error = Assert.Throws<DomainException>(
            () => Order.Place(AVenue, Guid.Empty, "María Quadro", OrderCode.First, [AGinTonic()]));

        Assert.Equal(Order.ErrorCodes.NightRequired, error.Code);
    }

    [Fact]
    public void Place_WhenVenueIdIsEmpty_ThrowsVenueRequired()
    {
        DomainException error = Assert.Throws<DomainException>(
            () => Order.Place(Guid.Empty, ANight, "María Quadro", OrderCode.First, [AGinTonic()]));

        Assert.Equal(Order.ErrorCodes.VenueRequired, error.Code);
    }

    // Criterion 3 of US-11, at the deepest level: an order nobody can be called
    // for is an order the bar cannot hand over.
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Place_WhenThereIsNoName_ThrowsNameRequired(string name)
    {
        DomainException error = Assert.Throws<DomainException>(
            () => Order.Place(AVenue, ANight, name, OrderCode.First, [AGinTonic()]));

        Assert.Equal(Order.ErrorCodes.NameRequired, error.Code);
    }

    [Fact]
    public void Place_WhenTheNameIsLongerThanATicketFits_ThrowsNameLength()
    {
        DomainException error = Assert.Throws<DomainException>(
            () => Order.Place(AVenue, ANight, new string('a', Order.CustomerNameMaxLength + 1), OrderCode.First, [AGinTonic()]));

        Assert.Equal(Order.ErrorCodes.NameLength, error.Code);
    }

    [Fact]
    public void Place_WhenThereAreNoItems_ThrowsEmpty()
    {
        DomainException error = Assert.Throws<DomainException>(
            () => Order.Place(AVenue, ANight, "María Quadro", OrderCode.First, []));

        Assert.Equal(Order.ErrorCodes.Empty, error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Place_WhenALineAsksForNothing_ThrowsQuantityNotPositive(int quantity)
    {
        DomainException error = Assert.Throws<DomainException>(() => AnOrder(AGinTonic(quantity)));

        Assert.Equal(Order.ErrorCodes.QuantityNotPositive, error.Code);
    }

    // One line per product, with a quantity beside it. Two lines for the same
    // drink would let the same order disagree with itself about the note.
    [Fact]
    public void Place_WhenTheSameDrinkComesTwice_ThrowsDuplicateItem()
    {
        DomainException error = Assert.Throws<DomainException>(() => AnOrder(AGinTonic(), AGinTonic(2)));

        Assert.Equal(Order.ErrorCodes.DuplicateItem, error.Code);
    }

    [Fact]
    public void Place_WhenTheNoteIsTooLong_ThrowsNoteLength()
    {
        DomainException error = Assert.Throws<DomainException>(
            () => AnOrder(AGinTonic(note: new string('x', OrderItem.NoteMaxLength + 1))));

        Assert.Equal(Order.ErrorCodes.NoteLength, error.Code);
    }

    // The price is the venue's, read from its own menu at this moment. Nothing
    // the phone sends decides what anything costs.
    [Theory]
    [InlineData(0)]
    [InlineData(-100)]
    public void Place_WhenAPriceIsNotPositive_ThrowsPriceNotPositive(decimal price)
    {
        DomainException error = Assert.Throws<DomainException>(
            () => Order.Place(AVenue, ANight, "María Quadro", OrderCode.First, [new NewOrderItem(GinTonic, "Gin Tonic", price, 1, null)]));

        Assert.Equal(Order.ErrorCodes.PriceNotPositive, error.Code);
    }

    public class Paying
    {
        private static Order ACartOf(string name = "María Quadro") =>
            Order.Place(AVenue, ANight, name, OrderCode.Parse("K-4821"), [AGinTonic()]);

        [Fact]
        public void Pay_WhenItIsACart_MarksItPaidAndStampsTheMoment()
        {
            Order order = ACartOf();

            order.Pay(new DateTimeOffset(2026, 9, 17, 2, 30, 0, TimeSpan.Zero), PaymentMethod.Digital);

            Assert.Equal(OrderStatus.Paid, order.Status);
            Assert.Equal(new DateTimeOffset(2026, 9, 17, 2, 30, 0, TimeSpan.Zero), order.PaidAt);
        }

        // US-15: the KDS board tells barra from mesa by the method that paid
        // for the order, so the method has to survive past the moment of
        // payment instead of being spent choosing a strategy and forgotten.
        [Fact]
        public void Pay_WhenItIsACart_StoresThePaymentMethod()
        {
            Order order = ACartOf();

            order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

            Assert.Equal(PaymentMethod.Digital, order.Method);
        }

        // US-36: every paid order, however it was paid, goes into the queue of
        // one bar — the flow all the payment methods converge on.
        [Fact]
        public void Enqueue_WhenItIsPaid_GoesToTheBarGiven()
        {
            Order order = ACartOf();
            order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

            order.Enqueue(MainBar);

            Assert.Equal(MainBar, order.KdsId);
        }

        [Fact]
        public void Enqueue_WhenKdsIdIsEmpty_ThrowsKdsRequired()
        {
            Order order = ACartOf();
            order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

            DomainException error = Assert.Throws<DomainException>(() => order.Enqueue(Guid.Empty));

            Assert.Equal(Order.ErrorCodes.KdsRequired, error.Code);
            Assert.Equal(OrderStatus.Paid, order.Status);
        }

        // Paid is not yet in any bar: the bar is chosen for it right after.
        [Fact]
        public void Pay_WhenItIsACart_GoesToNoBarYet()
        {
            Order order = ACartOf();

            order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

            Assert.Null(order.KdsId);
        }

        // Criterion 6 is answered before this, by the idempotency key; this is
        // the invariant underneath it, so a bug there can never charge twice.
        [Fact]
        public void Pay_WhenItWasAlreadyPaid_ThrowsInvalidTransition()
        {
            Order order = ACartOf();
            order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

            DomainException error = Assert.Throws<DomainException>(() => order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }

        // Criterion 5: paid, and waiting at the bar. Nobody takes it from here
        // until the KDS exists, which is a later sprint.
        [Fact]
        public void Enqueue_WhenItIsPaid_PutsItInTheQueue()
        {
            Order order = ACartOf();
            order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

            order.Enqueue(MainBar);

            Assert.Equal(OrderStatus.Queued, order.Status);
        }

        [Fact]
        public void Enqueue_WhenItWasNotPaid_ThrowsInvalidTransition()
        {
            Order order = ACartOf();

            DomainException error = Assert.Throws<DomainException>(() => order.Enqueue(MainBar));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }

        // US-15: the KDS board learns about a new order through this, not by
        // polling — so a Queued that never raised it is a tablet that never
        // updates until somebody reloads by hand.
        [Fact]
        public void Enqueue_WhenItIsPaid_RaisesOrderQueued()
        {
            Order order = ACartOf();
            order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

            order.Enqueue(MainBar);

            OrderQueued raised = Assert.IsType<OrderQueued>(Assert.Single(order.DomainEvents));
            Assert.Equal(AVenue, raised.VenueId);
            Assert.Equal(MainBar, raised.KdsId);
        }

        [Fact]
        public void Enqueue_WhenItIsAlreadyQueued_ThrowsInvalidTransition()
        {
            Order order = ACartOf();
            order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);
            order.Enqueue(MainBar);

            DomainException error = Assert.Throws<DomainException>(() => order.Enqueue(MainBar));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }

        // US-24, criterion 3: cash leaves the order waiting at the till,
        // unpaid, and out of the bar's sight — so it raises nothing the board
        // would react to.
        [Fact]
        public void AwaitPayment_WhenItIsACart_LeavesItWaitingAtTheTillUnpaid()
        {
            Order order = ACartOf();

            order.AwaitPayment(PaymentMethod.Cash);

            Assert.Equal(OrderStatus.AwaitingPayment, order.Status);
            Assert.Equal(PaymentMethod.Cash, order.Method);
            Assert.Null(order.PaidAt);
            // The till hears about it, so its list updates on its own; the bar
            // does not react to this one.
            OrderAwaitingPayment raised = Assert.IsType<OrderAwaitingPayment>(Assert.Single(order.DomainEvents));
            Assert.Equal(AVenue, raised.VenueId);
        }

        [Fact]
        public void AwaitPayment_WhenItIsNotACart_ThrowsInvalidTransition()
        {
            Order order = ACartOf();
            order.AwaitPayment(PaymentMethod.Cash);

            DomainException error = Assert.Throws<DomainException>(() => order.AwaitPayment(PaymentMethod.Cash));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }

        // US-26: the cashier took the money. Paid now — the bar counts its age
        // from here, not from when the customer confirmed on the phone —
        // remembering which cashier took it for the till's own list of the
        // shift. Into a bar's queue next, like every paid order (US-36).
        [Fact]
        public void CollectCash_WhenItAwaitsPayment_PaysItAndRemembersWhoCollected()
        {
            Order order = ACartOf();
            order.AwaitPayment(PaymentMethod.Cash);

            order.CollectCash(new DateTimeOffset(2026, 9, 17, 2, 30, 0, TimeSpan.Zero), "laura.caja");

            Assert.Equal(OrderStatus.Paid, order.Status);
            Assert.Equal(new DateTimeOffset(2026, 9, 17, 2, 30, 0, TimeSpan.Zero), order.PaidAt);
            Assert.Equal("laura.caja", order.CollectedBy);
            Assert.Null(order.KdsId);
            // For the till, which loses one from its list. The bar hears of it
            // when it is queued.
            Assert.Equal(
                AVenue,
                Assert.IsType<OrderCollected>(Assert.Single(order.DomainEvents, raised => raised is not OrderAwaitingPayment)).VenueId);
        }

        [Fact]
        public void CollectCash_WhenItIsNotWaitingForCash_ThrowsInvalidTransition()
        {
            Order order = ACartOf();

            DomainException error = Assert.Throws<DomainException>(() => order.CollectCash(DateTimeOffset.UtcNow, "laura.caja"));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void CollectCash_WhenNobodyCollectedIt_ThrowsCollectorRequired(string cashier)
        {
            Order order = ACartOf();
            order.AwaitPayment(PaymentMethod.Cash);

            DomainException error = Assert.Throws<DomainException>(() => order.CollectCash(DateTimeOffset.UtcNow, cashier));

            Assert.Equal(Order.ErrorCodes.CollectorRequired, error.Code);
        }

        // Cash only becomes money at the till: nothing else may skip it.
        [Fact]
        public void Pay_WhenItAwaitsCash_ThrowsInvalidTransition()
        {
            Order order = ACartOf();
            order.AwaitPayment(PaymentMethod.Cash);

            DomainException error = Assert.Throws<DomainException>(() => order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Cash));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }
    }

    public class Preparing
    {
        private static readonly DateTimeOffset PaidAt = new(2026, 9, 17, 2, 30, 0, TimeSpan.Zero);

        private static Order APaidOrder()
        {
            Order order = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4821"), [AGinTonic()]);
            order.Pay(PaidAt, PaymentMethod.Digital);

            return order;
        }

        private static Order AQueuedOrder()
        {
            Order order = APaidOrder();
            order.Enqueue(MainBar);
            order.ClearDomainEvents();

            return order;
        }

        private static Order AnOrderInPreparation()
        {
            Order order = AQueuedOrder();
            order.StartPreparing(DateTimeOffset.UtcNow);
            order.ClearDomainEvents();

            return order;
        }

        // US-16, criterion 1: the bar took it, so it leaves Nuevos.
        [Fact]
        public void StartPreparing_WhenQueued_MovesItToInPreparation()
        {
            Order order = AQueuedOrder();

            order.StartPreparing(DateTimeOffset.UtcNow);

            Assert.Equal(OrderStatus.InPreparation, order.Status);
        }

        // US-36, for US-47: the metrics measure how long the bar took, and can
        // only measure what was stamped when it happened.
        [Fact]
        public void StartPreparing_WhenQueued_StampsWhenThePreparationStarted()
        {
            Order order = AQueuedOrder();

            order.StartPreparing(PaidAt.AddMinutes(3));

            Assert.Equal(PaidAt.AddMinutes(3), order.PreparationStartedAt);
        }

        // A double tap a minute later did not start it again.
        [Fact]
        public void StartPreparing_WhenAlreadyInPreparation_KeepsWhenItFirstStarted()
        {
            Order order = AQueuedOrder();
            order.StartPreparing(PaidAt.AddMinutes(3));

            order.StartPreparing(PaidAt.AddMinutes(4));

            Assert.Equal(PaidAt.AddMinutes(3), order.PreparationStartedAt);
        }

        // Taken by mistake: nobody was preparing it, so neither is the stamp.
        [Fact]
        public void ReturnToQueue_WhenInPreparation_ForgetsWhenThePreparationStarted()
        {
            Order order = AnOrderInPreparation();

            order.ReturnToQueue();

            Assert.Null(order.PreparationStartedAt);
        }

        [Fact]
        public void StartPreparing_WhenQueued_RaisesOrderPreparationStarted()
        {
            Order order = AQueuedOrder();

            order.StartPreparing(DateTimeOffset.UtcNow);

            OrderPreparationStarted raised = Assert.IsType<OrderPreparationStarted>(Assert.Single(order.DomainEvents));
            Assert.Equal(AVenue, raised.VenueId);
        }

        // US-16, criterion 3: a double tap, or a retry over a bad signal, asks
        // for what already happened. It is already true, so nothing changes
        // and the board is not told about a change that did not happen.
        [Fact]
        public void StartPreparing_WhenAlreadyInPreparation_ChangesNothing()
        {
            Order order = AnOrderInPreparation();

            order.StartPreparing(DateTimeOffset.UtcNow);

            Assert.Equal(OrderStatus.InPreparation, order.Status);
            Assert.Empty(order.DomainEvents);
        }

        [Fact]
        public void StartPreparing_WhenNotYetQueued_ThrowsInvalidTransition()
        {
            Order order = APaidOrder();

            DomainException error = Assert.Throws<DomainException>(() => order.StartPreparing(DateTimeOffset.UtcNow));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }

        // US-16, criterion 4: taken by mistake, back among the new ones.
        [Fact]
        public void ReturnToQueue_WhenInPreparation_PutsItBackInTheQueue()
        {
            Order order = AnOrderInPreparation();

            order.ReturnToQueue();

            Assert.Equal(OrderStatus.Queued, order.Status);
        }

        // The age on the board is counted from here, so keeping it is what
        // "conservando su antigüedad original" means.
        [Fact]
        public void ReturnToQueue_WhenInPreparation_KeepsWhenItWasPaid()
        {
            Order order = AnOrderInPreparation();

            order.ReturnToQueue();

            Assert.Equal(PaidAt, order.PaidAt);
        }

        [Fact]
        public void ReturnToQueue_WhenInPreparation_RaisesOrderRequeued()
        {
            Order order = AnOrderInPreparation();

            order.ReturnToQueue();

            OrderRequeued raised = Assert.IsType<OrderRequeued>(Assert.Single(order.DomainEvents));
            Assert.Equal(AVenue, raised.VenueId);
        }

        [Fact]
        public void ReturnToQueue_WhenAlreadyQueued_ChangesNothing()
        {
            Order order = AQueuedOrder();

            order.ReturnToQueue();

            Assert.Equal(OrderStatus.Queued, order.Status);
            Assert.Empty(order.DomainEvents);
        }

        [Fact]
        public void ReturnToQueue_WhenNeverQueued_ThrowsInvalidTransition()
        {
            Order order = APaidOrder();

            DomainException error = Assert.Throws<DomainException>(order.ReturnToQueue);

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }
    }

    public class ReadyAndDelivered
    {
        private static readonly DateTimeOffset PaidAt = new(2026, 9, 28, 1, 0, 0, TimeSpan.Zero);

        private static readonly DateTimeOffset DeliveredAt = PaidAt.AddMinutes(9);

        private static Order AnOrderInPreparation()
        {
            Order order = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4821"), [AGinTonic()]);
            order.Pay(PaidAt, PaymentMethod.Digital);
            order.Enqueue(MainBar);
            order.StartPreparing(DateTimeOffset.UtcNow);
            order.ClearDomainEvents();

            return order;
        }

        private static Order AReadyOrder()
        {
            Order order = AnOrderInPreparation();
            order.MarkReady(DateTimeOffset.UtcNow);
            order.ClearDomainEvents();

            return order;
        }

        private static Order ADeliveredOrder()
        {
            Order order = AReadyOrder();
            order.Deliver(DeliveredAt);
            order.ClearDomainEvents();

            return order;
        }

        // US-18, criterion 1.
        [Fact]
        public void MarkReady_WhenInPreparation_MovesItToReady()
        {
            Order order = AnOrderInPreparation();

            order.MarkReady(DateTimeOffset.UtcNow);

            Assert.Equal(OrderStatus.Ready, order.Status);
        }

        // US-36, for US-47: when the drink was made, stamped once.
        [Fact]
        public void MarkReady_WhenInPreparation_StampsWhenItBecameReady()
        {
            Order order = AnOrderInPreparation();

            order.MarkReady(PaidAt.AddMinutes(7));

            Assert.Equal(PaidAt.AddMinutes(7), order.ReadyAt);
        }

        [Fact]
        public void MarkReady_WhenAlreadyReady_KeepsWhenItFirstBecameReady()
        {
            Order order = AnOrderInPreparation();
            order.MarkReady(PaidAt.AddMinutes(7));

            order.MarkReady(PaidAt.AddMinutes(8));

            Assert.Equal(PaidAt.AddMinutes(7), order.ReadyAt);
        }

        // Marked ready by mistake: it was not, and the stamp goes with it.
        [Fact]
        public void ReturnToPreparation_WhenReady_ForgetsWhenItBecameReady()
        {
            Order order = AReadyOrder();

            order.ReturnToPreparation();

            Assert.Null(order.ReadyAt);
        }

        // The event US-21's push will hang off, so it names the order.
        [Fact]
        public void MarkReady_WhenInPreparation_RaisesOrderReadyForThatOrder()
        {
            Order order = AnOrderInPreparation();

            order.MarkReady(DateTimeOffset.UtcNow);

            OrderReady raised = Assert.IsType<OrderReady>(Assert.Single(order.DomainEvents));
            Assert.Equal(AVenue, raised.VenueId);
            Assert.Equal(order.Id, raised.OrderId);
        }

        // A double tap: already true, so nothing changes — and with nothing to
        // save, the audit stamp, which is the board's clock, does not move.
        [Fact]
        public void MarkReady_WhenAlreadyReady_ChangesNothing()
        {
            Order order = AReadyOrder();

            order.MarkReady(DateTimeOffset.UtcNow);

            Assert.Equal(OrderStatus.Ready, order.Status);
            Assert.Empty(order.DomainEvents);
        }

        // "Sólo desde En preparación": a queued order has to be prepared first.
        [Fact]
        public void MarkReady_WhenStillQueued_ThrowsInvalidTransition()
        {
            Order order = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4821"), [AGinTonic()]);
            order.Pay(PaidAt, PaymentMethod.Digital);
            order.Enqueue(MainBar);

            DomainException error = Assert.Throws<DomainException>(() => order.MarkReady(DateTimeOffset.UtcNow));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }

        // Marked ready by mistake: back to the bar.
        [Fact]
        public void ReturnToPreparation_WhenReady_PutsItBackInPreparation()
        {
            Order order = AReadyOrder();

            order.ReturnToPreparation();

            Assert.Equal(OrderStatus.InPreparation, order.Status);
            Assert.IsType<OrderReturnedToPreparation>(Assert.Single(order.DomainEvents));
        }

        [Fact]
        public void ReturnToPreparation_WhenAlreadyInPreparation_ChangesNothing()
        {
            Order order = AnOrderInPreparation();

            order.ReturnToPreparation();

            Assert.Equal(OrderStatus.InPreparation, order.Status);
            Assert.Empty(order.DomainEvents);
        }

        // Delivered by hand, when the scan cannot be done.
        [Fact]
        public void Deliver_WhenReady_MarksItDeliveredAndStampsTheMoment()
        {
            Order order = AReadyOrder();

            order.Deliver(DeliveredAt);

            Assert.Equal(OrderStatus.Delivered, order.Status);
            Assert.Equal(DeliveredAt, order.DeliveredAt);
            Assert.IsType<OrderDelivered>(Assert.Single(order.DomainEvents));
        }

        [Fact]
        public void Deliver_WhenAlreadyDelivered_ChangesNothing()
        {
            Order order = ADeliveredOrder();

            order.Deliver(DeliveredAt.AddMinutes(1));

            Assert.Equal(DeliveredAt, order.DeliveredAt);
            Assert.Empty(order.DomainEvents);
        }

        [Fact]
        public void Deliver_WhenNotReadyYet_ThrowsInvalidTransition()
        {
            Order order = AnOrderInPreparation();

            DomainException error = Assert.Throws<DomainException>(() => order.Deliver(DeliveredAt));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }

        // "Deshacer": a mistaken tap is caught right away, so the order is Ready again.
        [Fact]
        public void UndoDelivery_WithinTheWindow_PutsItBackToReady()
        {
            Order order = ADeliveredOrder();

            order.UndoDelivery(DeliveredAt + Order.DeliveryUndoWindow);

            Assert.Equal(OrderStatus.Ready, order.Status);
            Assert.Null(order.DeliveredAt);
            Assert.IsType<OrderDeliveryUndone>(Assert.Single(order.DomainEvents));
        }

        // Delivered is final. The undo is a short grace, not a way to reopen
        // any order handed over during the night.
        [Fact]
        public void UndoDelivery_AfterTheWindow_ThrowsUndoWindowPassed()
        {
            Order order = ADeliveredOrder();

            DomainException error = Assert.Throws<DomainException>(
                () => order.UndoDelivery(DeliveredAt + Order.DeliveryUndoWindow + TimeSpan.FromSeconds(1)));

            Assert.Equal(Order.ErrorCodes.UndoWindowPassed, error.Code);
            Assert.Equal(OrderStatus.Delivered, order.Status);
        }

        [Fact]
        public void UndoDelivery_WhenNotDelivered_ThrowsInvalidTransition()
        {
            Order order = AReadyOrder();

            DomainException error = Assert.Throws<DomainException>(() => order.UndoDelivery(DeliveredAt));

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }
    }

    // US-23: only an order waiting to be paid at the till can be canceled —
    // by the cashier or by the customer. Once paid, by any method, it is the
    // bar's, and paid orders are not given back (docs/modelo-de-datos.md).
    public class Cancelling
    {
        private static Order AnOrderAwaitingPayment()
        {
            Order order = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4821"), [AGinTonic()]);
            order.AwaitPayment(PaymentMethod.Cash);
            order.ClearDomainEvents();

            return order;
        }

        [Fact]
        public void Cancel_WhenAwaitingPayment_MarksItCanceled()
        {
            Order order = AnOrderAwaitingPayment();

            order.Cancel();

            Assert.Equal(OrderStatus.Canceled, order.Status);
        }

        [Fact]
        public void Cancel_WhenAwaitingPayment_RaisesOrderCanceled()
        {
            Order order = AnOrderAwaitingPayment();

            order.Cancel();

            OrderCanceled raised = Assert.IsType<OrderCanceled>(Assert.Single(order.DomainEvents));
            Assert.Equal(AVenue, raised.VenueId);
        }

        // A double tap, or the cashier and the customer at the same time, is
        // not a second cancellation.
        [Fact]
        public void Cancel_WhenAlreadyCanceled_ChangesNothing()
        {
            Order order = AnOrderAwaitingPayment();
            order.Cancel();
            order.ClearDomainEvents();

            order.Cancel();

            Assert.Equal(OrderStatus.Canceled, order.Status);
            Assert.Empty(order.DomainEvents);
        }

        [Fact]
        public void Cancel_WhenPaidDigitally_ThrowsInvalidTransition()
        {
            Order order = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4821"), [AGinTonic()]);
            order.Pay(new DateTimeOffset(2026, 9, 30, 1, 0, 0, TimeSpan.Zero), PaymentMethod.Digital);
            order.Enqueue(MainBar);

            DomainException error = Assert.Throws<DomainException>(order.Cancel);

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
            Assert.Equal(OrderStatus.Queued, order.Status);
        }

        [Fact]
        public void Cancel_WhenTheTillAlreadyCollectedIt_ThrowsInvalidTransition()
        {
            Order order = AnOrderAwaitingPayment();
            order.CollectCash(new DateTimeOffset(2026, 9, 30, 1, 0, 0, TimeSpan.Zero), "laura.caja");
            order.Enqueue(MainBar);

            DomainException error = Assert.Throws<DomainException>(order.Cancel);

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
            Assert.Equal(OrderStatus.Queued, order.Status);
        }

        [Fact]
        public void Cancel_WhileStillACart_ThrowsInvalidTransition()
        {
            Order order = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4821"), [AGinTonic()]);

            DomainException error = Assert.Throws<DomainException>(order.Cancel);

            Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        }
    }

    // US-22: whoever holds the order's link hears of every move it makes, so
    // every event an order raises names it by the one thing that link carries.
    public class Following
    {
        private static readonly DateTimeOffset At = new(2026, 9, 30, 1, 0, 0, TimeSpan.Zero);

        /// <summary>Every move an order can make — paid in cash, digitally, or canceled — with who raised each one.</summary>
        private static List<(Order Order, IDomainEvent Raised)> EveryMove()
        {
            Order cash = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4821"), [AGinTonic()]);
            cash.AwaitPayment(PaymentMethod.Cash);
            cash.CollectCash(At, "laura.caja");
            cash.Enqueue(MainBar);

            Order digital = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4822"), [AGinTonic()]);
            digital.Pay(At, PaymentMethod.Digital);
            digital.Enqueue(MainBar);
            digital.Authorize();
            digital.StartPreparing(DateTimeOffset.UtcNow);
            digital.ReturnToQueue();
            digital.StartPreparing(DateTimeOffset.UtcNow);
            digital.MarkReady(DateTimeOffset.UtcNow);
            digital.ReturnToPreparation();
            digital.MarkReady(DateTimeOffset.UtcNow);
            digital.Deliver(At);
            digital.UndoDelivery(At);

            Order canceled = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4823"), [AGinTonic()]);
            canceled.AwaitPayment(PaymentMethod.Cash);
            canceled.Cancel();

            // Carried to a table and taken by a waiter (US-43): what the waiters see.
            Order atTable = Order.Place(AVenue, ANight, "María Quadro", OrderCode.Parse("K-4824"), [AGinTonic()]);
            atTable.ServeAtTable(Guid.CreateVersion7(), 5);
            atTable.PayFromBalance(At, atTable.Total);
            atTable.Enqueue(MainBar);
            atTable.StartPreparing(DateTimeOffset.UtcNow);
            atTable.MarkReady(DateTimeOffset.UtcNow);
            atTable.TakeToTable(Guid.CreateVersion7(), "Martín", At);

            return
            [
                .. cash.DomainEvents.Select(raised => (cash, raised)),
                .. digital.DomainEvents.Select(raised => (digital, raised)),
                .. canceled.DomainEvents.Select(raised => (canceled, raised)),
                .. atTable.DomainEvents.Select(raised => (atTable, raised)),
            ];
        }

        [Fact]
        public void DomainEvents_ForEveryMove_NameTheOrderByItsTrackingToken()
        {
            Assert.All(
                EveryMove(),
                move => Assert.Equal(move.Order.TrackingToken, Assert.IsAssignableFrom<IOrderChanged>(move.Raised).TrackingToken));
        }

        // US-36: only the board of the order's own bar redraws for a move, so
        // every move a board shows names that bar — and only those moves.
        [Fact]
        public void DomainEvents_ForEveryMoveOnTheBoard_NameTheBarItIsIn()
        {
            string[] onTheBoard =
            [
                nameof(OrderQueued), nameof(OrderPreparationStarted), nameof(OrderRequeued), nameof(OrderReady),
                nameof(OrderReturnedToPreparation), nameof(OrderDelivered), nameof(OrderDeliveryUndone), nameof(OrderAuthorized),
            ];

            List<(Order Order, IDomainEvent Raised)> moves = EveryMove();

            Assert.All(
                moves.Where(move => onTheBoard.Contains(move.Raised.GetType().Name)),
                move => Assert.Equal(MainBar, Assert.IsAssignableFrom<IBoardChanged>(move.Raised).KdsId));
            Assert.All(
                moves.Where(move => !onTheBoard.Contains(move.Raised.GetType().Name)),
                move => Assert.IsNotAssignableFrom<IBoardChanged>(move.Raised));
        }

        // Not one kind of move left out of the walk above: a new one raised
        // without the token is a customer's screen that misses that move.
        [Fact]
        public void DomainEvents_ForEveryMove_CoverEveryKindOfOrderEvent()
        {
            IEnumerable<string> everyKind = typeof(Order).Assembly.GetTypes()
                .Where(type => type.Namespace == typeof(Order).Namespace && typeof(IDomainEvent).IsAssignableFrom(type) && !type.IsInterface)
                .Select(type => type.Name);

            Assert.Equal(
                everyKind.Order(),
                EveryMove().Select(move => move.Raised.GetType().Name).Distinct().Order());
        }
    }

    // US-41: an order from a VIP table is carried to it, and says which one
    // ("Mesa 5") for as long as the order exists.
    [Fact]
    public void ServeAtTable_WhenInTheCart_KeepsTheTableAndItsNumber()
    {
        Order order = AnOrder();
        Guid table = Guid.CreateVersion7();

        order.ServeAtTable(table, 5);

        Assert.Equal(table, order.TableId);
        Assert.Equal(5, order.TableNumber);
    }

    [Fact]
    public void ServeAtTable_WhenAlreadyPaid_ThrowsInvalidTransition()
    {
        Order order = AnOrder();
        order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

        DomainException error = Assert.Throws<DomainException>(() => order.ServeAtTable(Guid.CreateVersion7(), 5));

        Assert.Equal(Order.ErrorCodes.InvalidTransition, error.Code);
        Assert.Null(order.TableId);
    }

    [Fact]
    public void Place_WhenNew_IsNotForAnyTable()
    {
        Order order = AnOrder();

        Assert.Null(order.TableId);
        Assert.Null(order.TableNumber);
    }

    // US-41: what came out of the table's balance is kept apart from the
    // method, so US-42 can add what was paid on top and the sales (US-48) can
    // tell one from the other.
    [Fact]
    public void PayFromBalance_WhenItCoversTheOrder_PaysItAndKeepsWhatTheBalanceGave()
    {
        Order order = AnOrder();
        DateTimeOffset at = DateTimeOffset.UtcNow;

        order.PayFromBalance(at, order.Total);

        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(PaymentMethod.VipBalance, order.Method);
        Assert.Equal(at, order.PaidAt);
        Assert.Equal(order.Total, order.BalanceAmount);
    }

    [Fact]
    public void PayFromBalance_WhenItIsMoreThanTheOrder_ThrowsBalanceAmountOutOfRange()
    {
        Order order = AnOrder();

        DomainException error = Assert.Throws<DomainException>(() => order.PayFromBalance(DateTimeOffset.UtcNow, order.Total + 1));

        Assert.Equal(Order.ErrorCodes.BalanceAmountOutOfRange, error.Code);
        Assert.Equal(OrderStatus.Cart, order.Status);
    }

    // US-42: the balance gives what it has and the phone pays the rest.
    [Fact]
    public void PayFromBalance_WhenItCoversPartOfTheOrder_KeepsOnlyWhatTheBalanceGave()
    {
        Order order = AnOrder();

        order.PayFromBalance(DateTimeOffset.UtcNow, order.Total - 1);

        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(PaymentMethod.VipBalance, order.Method);
        Assert.Equal(order.Total - 1, order.BalanceAmount);
    }

    // US-42, a balance at zero is not a case apart: the difference is the total,
    // and the order is still the table's.
    [Fact]
    public void PayFromBalance_WhenTheBalanceGaveNothing_PaysItForTheTableAnyway()
    {
        Order order = AnOrder();

        order.PayFromBalance(DateTimeOffset.UtcNow, 0);

        Assert.Equal(OrderStatus.Paid, order.Status);
        Assert.Equal(PaymentMethod.VipBalance, order.Method);
        Assert.Equal(0, order.BalanceAmount);
    }

    [Fact]
    public void PayFromBalance_WhenItIsNegative_ThrowsBalanceAmountOutOfRange()
    {
        DomainException error = Assert.Throws<DomainException>(() => AnOrder().PayFromBalance(DateTimeOffset.UtcNow, -1));

        Assert.Equal(Order.ErrorCodes.BalanceAmountOutOfRange, error.Code);
    }

    [Fact]
    public void Pay_WhenPaidOnTheSpot_TakesNothingFromAnyBalance()
    {
        Order order = AnOrder();

        order.Pay(DateTimeOffset.UtcNow, PaymentMethod.Digital);

        Assert.Null(order.BalanceAmount);
    }

    // Found in review: a balance payment that skipped PayFromBalance would
    // leave no record of what the balance gave.
    [Fact]
    public void Pay_WhenTheMethodIsTheTablesBalance_ThrowsBalanceNeedsItsAmount()
    {
        Order order = AnOrder();

        DomainException error = Assert.Throws<DomainException>(() => order.Pay(DateTimeOffset.UtcNow, PaymentMethod.VipBalance));

        Assert.Equal(Order.ErrorCodes.BalanceNeedsItsAmount, error.Code);
        Assert.Equal(OrderStatus.Cart, order.Status);
    }
}

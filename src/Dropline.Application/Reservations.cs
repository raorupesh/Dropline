namespace Dropline.Application;

public interface IReservationStore
{
    Task<Guid?> ReserveAsync(Guid dropId, Guid customerId, CancellationToken cancellation);
}

public interface IExpiryStore
{
    Task<bool> ExpireAsync(Guid reservationId, CancellationToken cancellation);
}

// The trusted adapter must derive customerId from identity and check admission.
public sealed class ReserveItem(IReservationStore store)
{
    public Task<Guid?> ExecuteAsync(Guid dropId, Guid customerId, CancellationToken cancellation = default)
    {
        if (dropId == Guid.Empty) throw new ArgumentException("Drop required.", nameof(dropId));
        if (customerId == Guid.Empty) throw new ArgumentException("Customer required.", nameof(customerId));
        cancellation.ThrowIfCancellationRequested();
        return store.ReserveAsync(dropId, customerId, cancellation);
    }
}

public sealed class ExpireHold(IExpiryStore store)
{
    public Task<bool> ExecuteAsync(Guid reservationId, CancellationToken cancellation = default)
    {
        if (reservationId == Guid.Empty) throw new ArgumentException("Reservation required.", nameof(reservationId));
        cancellation.ThrowIfCancellationRequested();
        return store.ExpireAsync(reservationId, cancellation);
    }
}

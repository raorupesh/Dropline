namespace Dropline.Domain;

public enum ReservationState { Held, Paying, Paid, Released }

public sealed class Reservation
{
    public DateTimeOffset ExpiresAt { get; }
    public ReservationState State { get; private set; } = ReservationState.Held;

    private Reservation(DateTimeOffset expiresAt) => ExpiresAt = expiresAt;

    public static Reservation Create(DateTimeOffset now, DateTimeOffset opens, DateTimeOffset closes, int quantity)
    {
        if (quantity != 1) throw new ArgumentOutOfRangeException(nameof(quantity));
        if (now < opens || now >= closes) throw new InvalidOperationException("Drop is closed.");
        var duration = TimeSpan.FromMinutes(2);
        return new Reservation(closes - now <= duration ? closes : now + duration);
    }

    // The caller must lock the persisted attempt and validate all permissions first.
    public bool TryBeginPayment(DateTimeOffset now) =>
        now < ExpiresAt && Transition(ReservationState.Held, ReservationState.Paying);

    public bool TryExpire(DateTimeOffset now) =>
        now >= ExpiresAt && Transition(ReservationState.Held, ReservationState.Released);

    public bool TryConfirmCapture() => Transition(ReservationState.Paying, ReservationState.Paid);

    public bool TryConfirmDeclineOrVoid() => Transition(ReservationState.Paying, ReservationState.Released);

    private bool Transition(ReservationState expected, ReservationState next)
    {
        if (State != expected) return false;
        State = next;
        return true;
    }
}

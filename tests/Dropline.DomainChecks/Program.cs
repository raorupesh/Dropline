using Dropline.Domain;

var start = DateTimeOffset.UnixEpoch;
var end = start.AddMinutes(5);
Reservation Hold() => Reservation.Create(start, start, end, 1);
void Check(bool passed, string name)
{
    if (!passed) throw new Exception(name);
    Console.WriteLine($"PASS {name}");
}

var hold = Hold();
Check(hold.ExpiresAt == start.AddMinutes(2), "default duration");
Check(!hold.TryBeginPayment(hold.ExpiresAt) && hold.TryExpire(hold.ExpiresAt)
    && !hold.TryExpire(end), "expiry wins at boundary and releases once");
Check(Reservation.Create(end.AddSeconds(-1), start, end, 1).ExpiresAt == end, "sale close caps hold");
hold = Hold();
Check(hold.TryBeginPayment(start) && !hold.TryBeginPayment(start)
    && !hold.TryExpire(end), "in-flight payment survives expiry");
Check(hold.TryConfirmCapture() && !hold.TryConfirmCapture()
    && !hold.TryConfirmDeclineOrVoid(), "capture is final");
hold = Hold();
Check(hold.TryBeginPayment(start) && hold.TryConfirmDeclineOrVoid()
    && !hold.TryConfirmCapture(), "void is final");
foreach (var qty in new[] { -1, 0, 2 })
{
    try { Reservation.Create(start, start, end, qty); throw new Exception("Invalid quantity accepted"); }
    catch (ArgumentOutOfRangeException) { Check(true, $"reject quantity {qty}"); }
}

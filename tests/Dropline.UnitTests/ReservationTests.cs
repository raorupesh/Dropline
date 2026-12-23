using Dropline.Application;
using Xunit;

namespace Dropline.UnitTests;

public sealed class ReservationTests
{
    private sealed class UnexpectedStore : IReservationStore, IExpiryStore
    {
        public Task<Guid?> ReserveAsync(Guid dropId, Guid customerId, CancellationToken cancellation) =>
            throw new InvalidOperationException("Store must not be called.");

        public Task<bool> ExpireAsync(Guid reservationId, CancellationToken cancellation) =>
            throw new InvalidOperationException("Store must not be called.");
    }

    [Fact]
    public async Task RejectsMissingIdsBeforePersistence()
    {
        var reserve = new ReserveItem(new UnexpectedStore());
        await Assert.ThrowsAsync<ArgumentException>(() => reserve.ExecuteAsync(Guid.Empty, Guid.NewGuid()));
        await Assert.ThrowsAsync<ArgumentException>(() => reserve.ExecuteAsync(Guid.NewGuid(), Guid.Empty));
        await Assert.ThrowsAsync<ArgumentException>(() => new ExpireHold(new UnexpectedStore()).ExecuteAsync(Guid.Empty));
    }

    [Fact]
    public async Task CancellationPreventsDispatch()
    {
        var token = new CancellationToken(true);
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new ReserveItem(new UnexpectedStore()).ExecuteAsync(Guid.NewGuid(), Guid.NewGuid(), token));
        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            new ExpireHold(new UnexpectedStore()).ExecuteAsync(Guid.NewGuid(), token));
    }
}

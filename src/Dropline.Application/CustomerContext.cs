namespace Dropline.Application;

// Populated only after server-side session validation.
public sealed record CustomerContext(Guid UserId, Guid CustomerId, Guid SessionId, string DisplayName);

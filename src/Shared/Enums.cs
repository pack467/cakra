namespace Shared;

public enum DeviceStatus
{
    Offline = 0,
    Locked = 1,
    InUse = 2,
    Expiring = 3,
    Maintenance = 4,
    Tamper = 5,
}

public enum ClientSessionState
{
    Booting = 0,
    Locked = 1,
    Authenticating = 2,
    Active = 3,
    Paused = 4,
    Expiring = 5,
    Closing = 6,
    Offline = 7,
    Maintenance = 8,
}

public enum SessionStatus
{
    Active = 0,
    Paused = 1,
    Recovering = 2,
    Closed = 3,
}

public enum LedgerKind
{
    TopUp = 0,
    Bonus = 1,
    SessionCharge = 2,
    Purchase = 3,
    Refund = 4,
    Reversal = 5,
    Adjustment = 6,
}

public enum UserRole
{
    Operator = 0,
    Admin = 1,
    Owner = 2,
}

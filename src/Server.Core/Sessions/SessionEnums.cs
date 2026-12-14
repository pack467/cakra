namespace Server.Core.Sessions;

public enum SessionType
{
    PrepaidGuest = 0,
    PostpaidGuest = 1,
    Member = 2,
}

public enum SessionEndReason
{
    Logout = 0,
    Expired = 1,
    OperatorClosed = 2,
    PowerLoss = 3,
}

public enum PostpaidBillingStatus
{
    NotApplicable = 0,
    PendingPayment = 1,
    Paid = 2,
    Waived = 3,
}

public enum SessionSegmentKind
{
    Active = 0,
    Paused = 1,
    RecoveryGap = 2,
}

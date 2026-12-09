namespace FinTrack.Api.Security;

public static class Roles
{
    public const string Admin = "fintrack-admin";
    public const string Accountant = "fintrack-accountant";
    public const string Viewer = "fintrack-viewer";
}

public static class Policies
{
    public const string CanRead = nameof(CanRead);
    public const string CanWrite = nameof(CanWrite);
    public const string CanApprove = nameof(CanApprove);
}

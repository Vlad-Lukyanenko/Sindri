namespace Sindri.Core.Enums;

public static class RegistrationModes
{
    public const string Disabled = "Disabled";
    public const string InviteOnly = "InviteOnly";
    public const string Public = "Public";

    public static bool IsValid(string? value) =>
        value is Disabled or InviteOnly or Public;
}

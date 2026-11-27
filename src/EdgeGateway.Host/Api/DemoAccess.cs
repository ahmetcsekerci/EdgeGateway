using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Core.Security;

namespace EdgeGateway.Host.Api;

/// <summary>Public demo access, explicitly enabled only in Development.</summary>
public static class DemoAccess
{
    public const string Username = "demo-admin";
    public const string Password = "EdgeGatewayDemo!2026";

    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment) =>
        environment.IsDevelopment() && configuration.GetValue<bool>("Demo:Enabled");

    public static IResult Credentials(IConfiguration configuration, IHostEnvironment environment,
        HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return IsEnabled(configuration, environment)
            ? Results.Ok(new DemoCredentialsResponse { Username = Username, Password = Password })
            : Results.NoContent();
    }

    public static async Task EnsureAccountAsync(IUserRepository users, IConfiguration configuration,
        IHostEnvironment environment, CancellationToken ct = default)
    {
        if (!IsEnabled(configuration, environment)) return;

        // A separate managed account also works with an existing database whose
        // original administrator password is unknown. Never replace that account.
        var account = await users.GetByUsernameAsync(Username, ct);
        if (account is null)
        {
            await users.CreateAsync(new UserAccount
            {
                Username = Username,
                PasswordHash = PasswordHasher.Hash(Password),
                FullName = "Demo Administrator",
                Role = "admin",
                Enabled = true,
                ReceiveAlarmEmails = false,
                CreatedAt = DateTimeOffset.UtcNow,
            }, ct);
            return;
        }

        if (!PasswordHasher.Verify(Password, account.PasswordHash))
            await users.SetPasswordHashAsync(account.Id, PasswordHasher.Hash(Password), ct);

        if (!account.Enabled || account.Role != "admin")
            await users.UpdateWithAdminInvariantAsync(account.Id, account.FullName, "admin", true,
                account.Email, account.Phone, account.ManagerId, account.ReceiveAlarmEmails, ct);
    }
}

public sealed class DemoCredentialsResponse
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

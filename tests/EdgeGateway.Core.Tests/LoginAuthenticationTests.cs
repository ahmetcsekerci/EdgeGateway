using EdgeGateway.Core.Abstractions;
using EdgeGateway.Core.Models;
using EdgeGateway.Host.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using Xunit;

namespace EdgeGateway.Core.Tests;

public sealed class LoginAuthenticationTests
{
    private const string Secret = "unit-test-secret-key-that-is-long-enough-1234567890";

    [Fact]
    public async Task MissingDatabaseUser_DoesNotFallBackToConfiguredCredentials()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = Secret,
                ["Jwt:Username"] = "deleted-admin",
                ["Jwt:Password"] = "configured-password",
                ["Auth:Users:0:Username"] = "deleted-admin",
                ["Auth:Users:0:Password"] = "configured-password",
                ["Auth:Users:0:Role"] = "admin",
            })
            .Build();
        var users = Substitute.For<IUserRepository>();
        users.GetByUsernameAsync("deleted-admin", Arg.Any<CancellationToken>())
            .Returns((UserAccount?)null);

        var result = await ApiEndpoints.Login(
            configuration,
            users,
            new LoginRequest
            {
                Username = "deleted-admin",
                Password = "configured-password",
            },
            CancellationToken.None);
        var context = new DefaultHttpContext();
        context.RequestServices = new ServiceCollection()
            .AddLogging()
            .BuildServiceProvider();
        context.Response.Body = new MemoryStream();

        await result.ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status401Unauthorized, context.Response.StatusCode);
        await users.DidNotReceiveWithAnyArgs()
            .TouchLastLoginAsync(default, default, default);
    }

    [Fact]
    public async Task InvalidPersistentRole_FailsClosedInsteadOfIssuingViewerToken()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Jwt:Secret"] = Secret,
            })
            .Build();
        var users = Substitute.For<IUserRepository>();
        users.GetByUsernameAsync("legacy-user", Arg.Any<CancellationToken>())
            .Returns(new UserAccount
            {
                Id = 42,
                Username = "legacy-user",
                PasswordHash = EdgeGateway.Core.Security.PasswordHasher.Hash("correct-password"),
                Role = "legacy-unknown-role",
                Enabled = true,
            });

        var result = await ApiEndpoints.Login(
            configuration,
            users,
            new LoginRequest { Username = "legacy-user", Password = "correct-password" },
            CancellationToken.None);
        var context = new DefaultHttpContext
        {
            RequestServices = new ServiceCollection().AddLogging().BuildServiceProvider(),
        };
        context.Response.Body = new MemoryStream();

        await result.ExecuteAsync(context);

        Assert.Equal(StatusCodes.Status403Forbidden, context.Response.StatusCode);
        await users.DidNotReceiveWithAnyArgs()
            .TouchLastLoginAsync(default, default, default);
    }
}

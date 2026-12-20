using System.Net;
using System.Net.Http.Headers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Payments.Api.Auth;

namespace Payments.UnitTests;

public class AuthTests : IClassFixture<AuthTests.Factory>
{
    static readonly string Key = Convert.ToBase64String(Enumerable.Range(1, 32).Select(i => (byte)i).ToArray());
    static readonly string OtherKey = Convert.ToBase64String(Enumerable.Range(50, 32).Select(i => (byte)i).ToArray());
    static readonly Guid User = Guid.NewGuid(), Company = Guid.NewGuid();

    public class Factory : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Jwt:SigningKey", Key);
            builder.ConfigureServices(s => s.AddSingleton<IStartupFilter, TestEndpoints>());
        }
    }

    // Test-only endpoints, mapped from the test assembly; no database involved.
    class TestEndpoints : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(e =>
            {
                e.MapGet("/test/approve", (CurrentUser u) => Results.Ok(new { u.UserId, u.CompanyId, approve = u.Has(Roles.Approve) }))
                    .RequireAuthorization("approve");
                e.MapGet("/test/enter", (CurrentUser u) => Results.Ok(u.CompanyId)).RequireAuthorization("enter");
            });
            next(app);
        };
    }

    readonly Factory _f;
    public AuthTests(Factory f) => _f = f;

    async Task<HttpResponseMessage> Get(string? token, string path = "/test/approve")
    {
        var c = _f.CreateClient();
        if (token != null) c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return await c.GetAsync(path);
    }

    static string Tok(string key, string role, DateTimeOffset? exp = null) =>
        TokenFactory.Create(key, User, Company, new[] { role }, exp ?? DateTimeOffset.UtcNow.AddMinutes(10));

    [Fact] public async Task No_token_is_401() => Assert.Equal(HttpStatusCode.Unauthorized, (await Get(null)).StatusCode);

    [Fact] public async Task Wrong_key_is_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(Tok(OtherKey, Roles.Approve))).StatusCode);

    [Fact] public async Task Expired_token_is_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await Get(Tok(Key, Roles.Approve, DateTimeOffset.UtcNow.AddMinutes(-10)))).StatusCode);

    [Fact] public async Task Missing_role_is_403() =>
        Assert.Equal(HttpStatusCode.Forbidden, (await Get(Tok(Key, Roles.Enter))).StatusCode);

    [Fact] public async Task Valid_role_is_200_and_company_matches()
    {
        var r = await Get(Tok(Key, Roles.Approve));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.Content.ReadAsStringAsync();
        Assert.Contains(Company.ToString(), body);
        Assert.Contains(User.ToString(), body);
    }
}

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Payments.Api.Errors;

namespace Payments.Api.Auth;

public static class AuthSetup
{
    public static IServiceCollection AddPaymentsAuth(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.AddScoped<CurrentUser>();
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
        {
            o.MapInboundClaims = false;
            o.Events = new JwtBearerEvents
            {
                OnChallenge = async c =>
                {
                    c.HandleResponse();
                    await Problems.Create(c.HttpContext, 401, "unauthorized", "Authentication is required.").ExecuteAsync(c.HttpContext);
                },
                OnForbidden = c =>
                    Problems.Create(c.HttpContext, 403, "forbidden_role", "You do not have the role required for this action.").ExecuteAsync(c.HttpContext),
            };
        });
        // Key read lazily so tests/hosts can supply it through any configuration source.
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<IConfiguration>((o, cfg) =>
            {
                var key = cfg["Jwt:SigningKey"];
                if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException("Jwt:SigningKey is not configured");
                o.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true, ValidIssuer = TokenFactory.Issuer,
                    ValidateAudience = true, ValidAudience = TokenFactory.Audience,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Convert.FromBase64String(key)),
                    NameClaimType = "sub", RoleClaimType = "role",
                };
            });
        services.AddAuthorizationBuilder()
            .AddPolicy("enter", p => p.RequireRole(Roles.Enter))
            .AddPolicy("approve", p => p.RequireRole(Roles.Approve));
        return services;
    }

    /// <summary>Maps a missing/invalid-claims CurrentUser read to 401.</summary>
    public static IApplicationBuilder UseUnauthorizedClaims(this IApplicationBuilder app) =>
        app.Use(async (ctx, next) =>
        {
            try { await next(); }
            catch (UnauthorizedClaimsException) when (!ctx.Response.HasStarted)
            {
                ctx.Response.Clear();
                await Problems.Create(ctx, 401, "unauthorized", "Authentication is required.").ExecuteAsync(ctx);
            }
            catch (BadHttpRequestException) when (!ctx.Response.HasStarted)
            {
                ctx.Response.Clear();
                await Problems.Create(ctx, 400, "validation_failed", "The request body could not be read.").ExecuteAsync(ctx);
            }
        });
}

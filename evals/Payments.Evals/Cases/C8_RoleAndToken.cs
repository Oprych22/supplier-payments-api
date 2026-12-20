using Payments.Api.Auth;
using Payments.Evals.Harness;

namespace Payments.Evals.Cases;

/// <summary>Enter-only token: 403 forbidden_role. No token, wrong signing key, token expired 10 minutes ago: 401. Nothing changes.</summary>
public sealed class C8_RoleAndToken : ICase
{
    public string Id => "C8";
    public bool Holdout => false;

    public async Task<CaseResult> RunAsync(EvalContext ctx, CancellationToken ct)
    {
        var w = await ctx.Seeder.CreateCompanyAsync(Id);
        var acct = await ctx.Seeder.CreateAccountAsync(w, 1000m);
        var ids = await ctx.Api.CreatePaymentsAsync(acct, [100m], ctx.Tokens.Enter(w, w.Alice));
        var id = ids[0];
        var wrongKey = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32));

        var enterOnly = await ctx.Api.ApproveAsync(id, ctx.Tokens.Enter(w, w.Dave));
        var none = await ctx.Api.ApproveAsync(id, null);
        var badSig = await ctx.Api.ApproveAsync(id, ctx.Tokens.Create(w.Bob, w.CompanyId, [Roles.Approve], key: wrongKey));
        var expired = await ctx.Api.ApproveAsync(id, ctx.Tokens.Create(w.Bob, w.CompanyId, [Roles.Approve], lifetime: TimeSpan.FromMinutes(-10)));

        var spent = await ctx.Seeder.SpentTotalAsync(acct);
        var awaiting = await ctx.Seeder.AwaitingCountAsync(acct);
        var pass = enterOnly is { Status: 403, Code: "forbidden_role" } && none.Status == 401 && badSig.Status == 401
                   && expired.Status == 401 && spent == 0m && awaiting == 1;
        return ctx.Finish(Id, pass, pass ? "" :
            $"enterOnly={enterOnly.Status}/{enterOnly.Code} none={none.Status} badSig={badSig.Status} expired={expired.Status} spent={spent} awaiting={awaiting}");
    }
}

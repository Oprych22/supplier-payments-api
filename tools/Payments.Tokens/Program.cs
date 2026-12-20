using Payments.Api.Auth;

const string Usage = "usage: JWT_SIGNING_KEY=<base64> Payments.Tokens --user <guid> --company <guid> --role <role> [--role ...] [--minutes 15]";
Guid? user = null, company = null;
var roles = new List<string>();
var minutes = 15;
if (args.Length % 2 != 0) { Console.Error.WriteLine(Usage); return 2; }
try
{
for (var i = 0; i < args.Length - 1; i += 2)
{
    switch (args[i])
    {
        case "--user": user = Guid.Parse(args[i + 1]); break;
        case "--company": company = Guid.Parse(args[i + 1]); break;
        case "--role": roles.Add(args[i + 1]); break;
        case "--minutes": minutes = int.Parse(args[i + 1]); break;
        default: Console.Error.WriteLine($"unknown option {args[i]}"); Console.Error.WriteLine(Usage); return 2;
    }
}
}
catch (Exception ex) when (ex is FormatException or OverflowException) { Console.Error.WriteLine(Usage); return 2; }
var key = Environment.GetEnvironmentVariable("JWT_SIGNING_KEY");
if (user is null || company is null || string.IsNullOrEmpty(key))
{
    Console.Error.WriteLine(Usage);
    return 2;
}
Console.WriteLine(TokenFactory.Create(key, user.Value, company.Value, roles, DateTimeOffset.UtcNow.AddMinutes(minutes)));
return 0;

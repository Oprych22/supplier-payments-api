namespace Payments.Evals.Harness;

/// <summary>Repo root, .env values and fixed endpoints. Environment variables win over .env.</summary>
public static class EvalEnv
{
    public const string BaseUrl = "http://127.0.0.1:8190";
    public static readonly string RepoRoot = FindRoot();
    static readonly Dictionary<string, string> DotEnv = LoadDotEnv();

    public static string Get(string key) =>
        Environment.GetEnvironmentVariable(key) is { Length: > 0 } v ? v
        : DotEnv.TryGetValue(key, out var d) ? d
        : throw new InvalidOperationException($"{key} not set in environment or .env");

    public static string SigningKey => Get("JWT_SIGNING_KEY");

    public static string ConnectionString =>
        $"Server=127.0.0.1,14331;Database=Payments;User Id=sa;Password={Get("MSSQL_SA_PASSWORD")};TrustServerCertificate=True;Connect Timeout=10";

    static string FindRoot()
    {
        foreach (var start in new[] { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
            for (var d = new DirectoryInfo(start); d != null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "Payments.sln"))) return d.FullName;
        throw new InvalidOperationException("Payments.sln not found above the working directory");
    }

    static Dictionary<string, string> LoadDotEnv()
    {
        var map = new Dictionary<string, string>();
        var path = Path.Combine(RepoRoot, ".env");
        if (!File.Exists(path)) return map;
        foreach (var raw in File.ReadAllLines(path))
        {
            var line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0 || line.StartsWith('#')) continue;
            var i = line.IndexOf('=');
            if (i <= 0) continue;
            map[line[..i].Trim()] = line[(i + 1)..].Trim().Trim('"');
        }
        return map;
    }
}

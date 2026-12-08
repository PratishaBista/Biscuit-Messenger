namespace API.Configuration;

/// <summary>
/// Minimal .env loader for local development. Reads KEY=VALUE lines from the first .env found in the
/// working directory or its parents (up to the repo root) and sets them as process environment
/// variables. Variables that are already set are never overwritten, so real environment configuration
/// (CI, containers, hosting) always wins. A .env file must never be shipped in a container image.
/// </summary>
public static class DotEnv
{
    public static void Load(int maxDepth = 3)
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (var i = 0; i <= maxDepth && dir is not null; i++, dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, ".env");
            if (!File.Exists(path)) continue;

            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line.StartsWith('#')) continue;

                var eq = line.IndexOf('=');
                if (eq <= 0) continue;

                var key = line[..eq].Trim();
                var value = line[(eq + 1)..].Trim().Trim('"');

                if (Environment.GetEnvironmentVariable(key) is null)
                {
                    Environment.SetEnvironmentVariable(key, value);
                }
            }
            return;
        }
    }
}

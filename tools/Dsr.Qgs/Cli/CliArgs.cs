namespace Dsr.Qgs.Cli;

internal sealed class CliArgs
{
    public string[] Positional { get; }
    public IReadOnlyDictionary<string, string?> Options { get; }
    public bool HasFlag(string name) => Options.ContainsKey(name);

    public string? Get(string name) => Options.TryGetValue(name, out var v) ? v : null;
    public string Require(string name) => Get(name) ?? throw new ArgumentException($"--{name} is required");

    private CliArgs(string[] positional, IReadOnlyDictionary<string, string?> options)
    {
        Positional = positional;
        Options = options;
    }

    // Parses: dsr-qgs <verb> [<noun>] [--key value] [--flag] [positional...]
    public static CliArgs Parse(string[] args)
    {
        var positional = new List<string>();
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);

        for (int i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                var key = a[2..];
                string? val = null;
                if (key.Contains('='))
                {
                    var idx = key.IndexOf('=');
                    val = key[(idx + 1)..];
                    key = key[..idx];
                }
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    val = args[i + 1];
                    i++;
                }
                options[key] = val;
            }
            else
            {
                positional.Add(a);
            }
        }
        return new CliArgs(positional.ToArray(), options);
    }
}

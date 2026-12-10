// OpenROM CLI — Universal ROM Compression Suite
// C# port of the Dart CLI by M5 Dev | GPL v3

namespace OpenRom.Cli;

/// <summary>Minimal GNU-style parser covering what the original CLI accepts.</summary>
internal sealed class CliArgs
{
    private enum Kind
    {
        Option,
        Multi,
        Flag,
    }

    private sealed record Spec(string Name, char? Abbr, Kind Kind, string? Default, string Help);

    private readonly List<Spec> _specs = [];
    private readonly Dictionary<string, string> _options = [];
    private readonly Dictionary<string, List<string>> _multi = [];
    private readonly HashSet<string> _flags = [];

    public CliArgs AddOption(string name, string help, char? abbr = null, string? defaultsTo = null)
    {
        _specs.Add(new Spec(name, abbr, Kind.Option, defaultsTo, help));
        return this;
    }

    public CliArgs AddMultiOption(string name, string help)
    {
        _specs.Add(new Spec(name, null, Kind.Multi, null, help));
        return this;
    }

    public CliArgs AddFlag(string name, string help, char? abbr = null)
    {
        _specs.Add(new Spec(name, abbr, Kind.Flag, null, help));
        return this;
    }

    /// <summary>Value of an option, its default, or null.</summary>
    public string? this[string name] =>
        _options.TryGetValue(name, out var value) ? value : _specs.First(s => s.Name == name).Default;

    public IReadOnlyList<string> Multi(string name) => _multi.TryGetValue(name, out var list) ? list : [];

    public bool Flag(string name) => _flags.Contains(name);

    public string Usage()
    {
        var lines = _specs.Select(s =>
        {
            var abbr = s.Abbr != null ? $"-{s.Abbr}, " : "    ";
            var def = s.Default != null ? $" (defaults to \"{s.Default}\")" : string.Empty;
            return $"{abbr}--{s.Name,-18} {s.Help}{def}";
        });
        return string.Join(Environment.NewLine, lines);
    }

    /// <exception cref="FormatException">Unknown option or missing value.</exception>
    public void Parse(IReadOnlyList<string> args)
    {
        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];

            if (arg == "--") break;

            if (arg.StartsWith("--", StringComparison.Ordinal))
            {
                var eq = arg.IndexOf('=');
                var name = eq >= 0 ? arg[2..eq] : arg[2..];
                var spec = _specs.FirstOrDefault(s => s.Name == name)
                    ?? throw new FormatException($"Could not find an option named \"--{name}\".");

                if (spec.Kind == Kind.Flag)
                {
                    if (eq >= 0) throw new FormatException($"Flag option \"--{name}\" should not be given a value.");
                    _flags.Add(name);
                    continue;
                }

                Store(spec, eq >= 0 ? arg[(eq + 1)..] : NextValue(args, ref i, $"--{name}"));
            }
            else if (arg.Length > 1 && arg[0] == '-')
            {
                // -o value, -ovalue, or grouped flags such as -qv
                for (var c = 1; c < arg.Length; c++)
                {
                    var abbr = arg[c];
                    var spec = _specs.FirstOrDefault(s => s.Abbr == abbr)
                        ?? throw new FormatException($"Could not find an option or flag \"-{abbr}\".");

                    if (spec.Kind == Kind.Flag)
                    {
                        _flags.Add(spec.Name);
                        continue;
                    }

                    var rest = arg[(c + 1)..];
                    Store(spec, rest.Length > 0 ? rest : NextValue(args, ref i, $"-{abbr}"));
                    break;
                }
            }
            // Positional arguments are ignored, as in the original
        }
    }

    private static string NextValue(IReadOnlyList<string> args, ref int i, string option)
    {
        if (i + 1 >= args.Count) throw new FormatException($"Missing argument for \"{option}\".");
        return args[++i];
    }

    private void Store(Spec spec, string value)
    {
        if (spec.Kind == Kind.Multi)
        {
            if (!_multi.TryGetValue(spec.Name, out var list)) _multi[spec.Name] = list = [];
            list.Add(value);
        }
        else
        {
            _options[spec.Name] = value;
        }
    }
}

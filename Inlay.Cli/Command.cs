namespace Inlay.Cli;

internal sealed record Command(string Verb, string? Subject, string Solution, string Configuration,
    string? Framework, string? Project, bool Json, bool DryRun, bool NoBuild, string[] Arguments)
{
    public const string Usage = """
        dotnet inlay generate | doctor | inspect [subject] | test [subject] | verify
          --solution <file.slnx>  --configuration <name>  --framework <tfm>
          --project <name or path>  --json  --dry-run  --no-build  -- <runner arguments>
        """;

    public static Command Parse(string[] args)
    {
        if (args.Length == 0 || args[0] is not ("test" or "inspect" or "verify" or "generate" or "doctor"))
            throw new ArgumentException(Usage);
        var verb = args[0];
        string? subject = null, solution = null, framework = null, project = null;
        string configuration = "Release";
        bool json = false, dry = false, noBuild = false;
        string[] pass = [];
        for (int i = 1; i < args.Length; i++)
        {
            string Value() => i+1 < args.Length && !args[i+1].StartsWith('-') ? args[++i]
                : throw new ArgumentException($"Missing value for {args[i]}.");
            switch (args[i])
            {
                case "--solution": solution = Value(); break;
                case "--configuration": configuration = Value(); break;
                case "--framework": framework = Value(); break;
                case "--project" when verb is "test" or "inspect": project = Value(); break;
                case "--json": json = true; break;
                case "--dry-run" when verb is "test" or "verify": dry = true; break;
                case "--no-build" when verb == "test": noBuild = true; break;
                case "--" when verb == "test": pass = args[(i+1)..]; i = args.Length; break;
                default:
                    if (args[i].StartsWith('-') || subject != null || verb is not ("inspect" or "test"))
                        throw new ArgumentException($"Unexpected argument {args[i]}.\n{Usage}");
                    subject = args[i];
                    break;
            }
        }
        if (json && !dry && verb is not ("inspect" or "doctor"))
            throw new ArgumentException("Use --json with inspect, doctor or --dry-run.");
        if (solution == null)
        {
            var files = Directory.GetFiles(Environment.CurrentDirectory, "*.slnx");
            if (files.Length != 1) throw new ArgumentException("Specify --solution <file.slnx>.");
            solution = files[0];
        }
        return new(verb, subject, Path.GetFullPath(solution), configuration, framework, project, json, dry, noBuild, pass);
    }
}

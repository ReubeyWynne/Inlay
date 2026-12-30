namespace Inlay.Cli;

internal sealed record Command(string Verb, string? Subject, string Solution, string Configuration,
    string? Framework, string? Project, bool Json, bool DryRun, bool NoBuild, string[] Arguments)
{
    public string? CheckName { get; init; }
    public bool Focused => Subject != null || CheckName != null;
    public string[] GapExclusions { get; init; } = [];
    public int Depth { get; init; }
    public string Format { get; init; } = "text";
    public string? Output { get; init; }
    public string Access { get; init; } = "public";
    public string? Baseline { get; init; }
    public string? WriteBaseline { get; init; }
    public bool CheckOutput { get; init; }
    public bool Strict { get; init; }
    public bool SkipImplementations { get; init; }
    public bool ShowExcluded { get; init; }
    public bool Enforce { get; init; }
    public string? Category { get; init; }
    public string? ExcludeCategory { get; init; }
    public string? Profile { get; init; }
    public string? Since { get; init; }
    public bool Record { get; init; }
    public bool Verbose { get; init; }
    public bool Report => IsReport(Verb);
    static bool IsReport(string verb) => verb is "describe" or "explain" or "gaps" or "inspect" or "mutate" or "audit";
    public bool Filtered => Category != null || ExcludeCategory != null || Profile != null || Since != null;

    public const string Usage = """
        dotnet inlay generate | doctor | inspect [subject] | explain <subject> [--show-excluded] | test [subject] | verify
        dotnet inlay mutate <member> [--check Type.Method] [--project name] [--depth 0..5] [--dry-run] [--json]
        dotnet inlay audit [subject] [--project name] [--json]
        dotnet inlay affected [--since origin/main] [--json]
        dotnet inlay test [--check Type.Method] [--record] [--affected] [--category name] [--exclude-category name] [--profile name] [--verbose]
        dotnet inlay describe [subject] [--format text|markdown|json] [--output path] [--check]
        dotnet inlay gaps [subject] [--strict] [--skip-implementations] [--exclude pattern] [--access public|internal|all] [--baseline path | --write-baseline path] [--enforce]
          --depth 0..5  follow calls to test helpers during live discovery
          --solution <file.slnx>  --configuration <name>  --framework <tfm>
          --project <name or path>  --json  --dry-run  --no-build  -- <runner arguments>
        """;

    public static Command Parse(string[] args)
    {
        if (args.Length == 0)
            throw new ArgumentException(Usage);
        var verb = args[0];
        var report = IsReport(verb);
        if (!report && verb is not ("test" or "verify" or "generate" or "doctor" or "affected"))
            throw new ArgumentException(Usage);
        string? checkName = null;
        var exclusions = new List<string>();
        var depth = 0;
        string? output = null, baseline = null, writeBaseline = null, category = null, exclude = null, profile = null;
        string? since = verb == "affected" ? "origin/main" : null;
        string format = "text", access = "public";
        bool checkOutput = false, strict = false, skipImplementations = false, showExcluded = false;
        bool enforce = false, record = false, verbose = false;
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
                case "--check" when verb is "test" or "mutate" && checkName == null: checkName = Value(); break;
                case "--exclude" when verb == "gaps": exclusions.Add(Value()); break;
                case "--record" when verb == "test": record = true; break;
                case "--verbose" when verb is "test" or "verify": verbose = true; break;
                case "--affected" when verb == "test": since ??= "origin/main"; break;
                case "--since" when verb is "test" or "affected": since = Value(); break;
                case "--category" when verb == "test": category = Value(); break;
                case "--exclude-category" when verb == "test": exclude = Value(); break;
                case "--profile" when verb == "test": profile = Value(); break;
                case "--write-baseline" when verb == "gaps": writeBaseline = Value(); break;
                case "--check" when verb == "describe": checkOutput = true; break;
                case "--format" when verb == "describe": format = Value(); break;
                case "--output" when verb == "describe": output = Value(); break;
                case "--access" when verb == "gaps": access = Value(); break;
                case "--baseline" when verb == "gaps": baseline = Value(); break;
                case "--strict" when verb == "gaps": strict = true; break;
                case "--skip-implementations" when verb == "gaps": skipImplementations = true; break;
                case "--show-excluded" when verb == "explain": showExcluded = true; break;
                case "--enforce" when verb == "gaps": enforce = true; break;
                case "--depth" when report || verb == "test":
                    if (!int.TryParse(Value(), out depth) || depth is < 0 or > 5)
                        throw new ArgumentException("Use --depth 0 to 5.");
                    break;
                case "--project" when report || verb == "test": project = Value(); break;
                case "--json": json = true; break;
                case "--dry-run" when verb is "test" or "verify" or "mutate": dry = true; break;
                case "--no-build" when verb == "test": noBuild = true; break;
                case "--" when verb == "test": pass = args[(i+1)..]; i = args.Length; break;
                default:
                    if (args[i].StartsWith('-') || subject != null || !report && verb != "test")
                        throw new ArgumentException($"Unexpected argument {args[i]}.\n{Usage}");
                    subject = args[i];
                    break;
            }
        }
        if (checkName != null && (verb == "test" && subject != null || !checkName.Contains('.') || checkName.StartsWith('.') || checkName.EndsWith('.')))
            throw new ArgumentException("Use --check Type.Method. Only mutate accepts a subject alongside --check.");
        if (noBuild && record) throw new ArgumentException("Recording results requires a build.");
        if (noBuild && (category != null || exclude != null || profile != null || since != null))
            throw new ArgumentException("Metadata and change filters require live discovery.");
        if (baseline != null && writeBaseline != null) throw new ArgumentException("Choose one baseline operation.");
        if (verb == "mutate" && subject == null) throw new ArgumentException("Specify a production member to mutate.");
        if (verb == "explain" && subject == null) throw new ArgumentException("Specify a subject to explain.");
        if (depth > 0 && (noBuild || verb == "test" && subject == null))
            throw new ArgumentException("Helper traversal requires live discovery with a subject for test.");
        if (access is not ("public" or "internal" or "all") || format is not ("text" or "markdown" or "json"))
            throw new ArgumentException(Usage);
        if (json && format == "markdown") throw new ArgumentException("Choose either Markdown or JSON.");
        if (output?.EndsWith(".md", StringComparison.OrdinalIgnoreCase) == true && format == "text") format = "markdown";
        if (checkOutput && (output == null || format != "markdown" || json))
            throw new ArgumentException("Use describe --check with --output and Markdown.");
        json |= format == "json";
        if (json && !dry && !report && verb is not ("doctor" or "affected"))
            throw new ArgumentException("Use --json with inspect, doctor or --dry-run.");
        if (solution == null)
        {
            var files = Directory.GetFiles(Environment.CurrentDirectory, "*.slnx");
            if (files.Length != 1) throw new ArgumentException("Specify --solution <file.slnx>.");
            solution = files[0];
        }
        return new(verb, subject, Path.GetFullPath(solution), configuration, framework, project, json, dry, noBuild, pass)
        {
            CheckName = checkName, GapExclusions = [.. exclusions], Depth = depth, Format = format, Output = output, Access = access,
            CheckOutput = checkOutput, Strict = strict, SkipImplementations = skipImplementations, ShowExcluded = showExcluded,
            Baseline = baseline, Enforce = enforce, WriteBaseline = writeBaseline,
            Category = category, ExcludeCategory = exclude, Profile = profile, Since = since, Record = record, Verbose = verbose
        };
    }
}

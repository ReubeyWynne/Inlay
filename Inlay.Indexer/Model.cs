namespace Inlay.Cli;

internal enum Mode { Assembly, Source, Contract, External }
internal sealed record Workspace(string Root, string Solution, string Configuration, string[] Projects, Owner[] Owners, string[] Diagnostics, string[] Imports);
internal sealed record Owner(string Path, string Tfm, string Version, string[] Production, string[] Companions, Dictionary<string,string> Properties, Dictionary<string,Item[]> Items)
{
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public Item[] Get(string name) => Items.GetValueOrDefault(name) ?? [];
    public string Get(string name, string fallback) => Properties.TryGetValue(name, out var value) && value.Length > 0 ? value : fallback;
}
internal sealed record Item(Dictionary<string,string> Metadata)
{
    public string this[string key] => Metadata.GetValueOrDefault(key) ?? "";
}
internal sealed record Runner(Owner Owner, Mode Mode, string Framework, string Path, string[] Files);
internal sealed record Check(Runner Runner, string Type, string Method, string File, int Line, string Kind, string[] Subjects);

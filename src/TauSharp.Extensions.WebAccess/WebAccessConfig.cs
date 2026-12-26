using System.Text.Json;
using TauSharp.Ai;

namespace TauSharp.Extensions.WebAccess;

public enum SearchService
{
    /// <summary>The services that the user set up, or Exa without an account when there is none.</summary>
    Automatic,
    Exa,
    Brave,
    Searxng,
}

/// <summary>
/// The user's settings, in <c>web-access.json</c> of the agent directory. They are not part of <c>settings.json</c>, because a
/// project could then open the user's own network to the agent or send searches to another server.
/// </summary>
public sealed record WebAccessConfig
{
    public SearchService Search { get; init; }
    /// <summary>Address of a SearXNG server that allows the JSON format.</summary>
    public string? SearxngUrl { get; init; }
    /// <summary>Names and addresses in the user's own network that <c>web_fetch</c> may open, such as <c>localhost</c>.</summary>
    public IReadOnlyList<string> AllowedHosts { get; init; } = [];

    public static string FileIn(string agentDir) => Path.Combine(agentDir, "web-access.json");

    /// <summary>Reads the file. Without one, everything has its default.</summary>
    public static WebAccessConfig Load(string agentDir)
    {
        var file = FileIn(agentDir);
        if (!File.Exists(file)) return new();
        try { return Json.Read<WebAccessConfig>(File.ReadAllText(file)) ?? new(); }
        catch (JsonException e) { throw new InvalidOperationException($"{file} is not valid: {e.Message}"); }
    }

    public void Save(string agentDir)
    {
        Directory.CreateDirectory(agentDir);
        AtomicFile.WriteAllText(FileIn(agentDir), Json.Write(this, true) + "\n");
    }
}

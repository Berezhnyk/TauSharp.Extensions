using System.Collections.Concurrent;
using System.Net;
using System.Text;
using TauSharp.Agent;
using TauSharp.Ai;
using TauSharp.CodingAgent;
using TauSharp.Extensibility;
using TauSharp.Extensions.WebAccess.Pages;

namespace TauSharp.Extensions.WebAccess.Tests;

/// <summary>Answers requests by address and keeps them.</summary>
sealed class FakeWeb : HttpMessageHandler
{
    readonly Dictionary<string, Func<HttpResponseMessage>> _answers = [];
    public ConcurrentQueue<(HttpRequestMessage Message, string Body)> Requests { get; } = [];

    /// <param name="start">The address starts with this.</param>
    public FakeWeb On(string start, string body, string? type = "text/html; charset=utf-8", int status = 200, string? location = null) => On(start, Encoding.UTF8.GetBytes(body), type, status, location);
    public FakeWeb On(string start, byte[] body, string? type, int status = 200, string? location = null)
    {
        _answers[start] = () =>
        {
            var response = new HttpResponseMessage((HttpStatusCode)status) { Content = new ByteArrayContent(body) };
            if (type is not null) response.Content.Headers.TryAddWithoutValidation("Content-Type", type);
            if (location is not null) response.Headers.Location = new(location, UriKind.RelativeOrAbsolute);
            return response;
        };
        return this;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Requests.Enqueue((request, request.Content is null ? "" : await request.Content.ReadAsStringAsync(ct)));
        var url = request.RequestUri!.AbsoluteUri;
        return _answers.Where(a => url.StartsWith(a.Key)).OrderByDescending(a => a.Key.Length).Select(a => a.Value).FirstOrDefault()?.Invoke() ?? new(HttpStatusCode.NotFound);
    }

    /// <summary>A reader for this web, in which every name leads to a public address.</summary>
    public PageReader Reader() => new(new NetworkGuard(() => [], (_, _) => Task.FromResult<IPAddress[]>([IPAddress.Parse("93.184.215.14")])), this);
}

/// <summary>TauSharp with the extension, a scripted model and an empty agent directory.</summary>
sealed class Session : IAsyncDisposable
{
    readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("web-access-");
    public string AgentDir => Path.Combine(_dir.FullName, "agent");
    public FauxApi Model { get; } = new();
    public ICredentialStore Credentials { get; } = new MemoryCredentialStore();
    public AgentRuntime Runtime { get; private set; } = null!;

    public static async Task<Session> StartAsync(FakeWeb? search = null, FakeWeb? pages = null)
    {
        var s = new Session();
        Directory.CreateDirectory(s.AgentDir);
        var registry = new ModelRegistry(s.Credentials, providers: []);
        registry.Register(s.Model);
        registry.Register(FauxApi.Provider());
        var services = new AgentServices { AgentDir = s.AgentDir, Models = registry, Loader = new(Path.Combine(s._dir.FullName, "cache")), BuiltIns = [new("web-access", () => new WebAccessExtension(search ?? new(), pages ?? new(), _ => null))] };
        s.Runtime = await AgentRuntime.CreateAsync(services, new() { Cwd = s._dir.FullName, Trust = true }, SessionStore.InMemory(s._dir.FullName));
        await s.Runtime.StartAsync();
        return s;
    }

    /// <summary>Lets the model call a tool and returns what it gets back.</summary>
    public async Task<ToolResultMessage> CallAsync(string tool, string arguments)
    {
        Model.Call(tool, Json.ParseObject(arguments)!).Reply("done");
        await Runtime.Session.PromptAsync("go");
        await Runtime.Session.WaitForIdleAsync();
        return Runtime.Session.Messages.OfType<ToolResultMessage>().Last();
    }

    public async ValueTask DisposeAsync() { await Runtime.DisposeAsync(); _dir.Delete(true); }
}

static class Extensions
{
    public static string AllText(this ToolResultMessage m) => string.Concat(m.Content.OfType<TextContent>().Select(c => c.Text));
}

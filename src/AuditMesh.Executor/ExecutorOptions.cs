using System.Text.RegularExpressions;
using Levante.AuditMesh.Sandbox;

namespace Levante.AuditMesh.Executor;

/// <summary>Written by the operator. A caller chooses a recipe by its name and cannot change anything in it.</summary>
internal sealed partial record ExecutorOptions
{
    public const string Section = "Executor";

    /// <summary>Marks everything this executor creates. Two executors on one machine need different names: each removes what it does not know.</summary>
    public string Installation { get; init; } = "auditmesh";

    /// <summary>SHA-256 of the token of the Host.</summary>
    public string TokenSha256 { get; init; } = string.Empty;

    /// <summary>Only for a private network of containers. The token and the source code travel without encryption.</summary>
    public bool AllowNonLoopback { get; init; }

    public string DockerSocket { get; init; } = "/var/run/docker.sock";

    /// <summary>Another runtime of containers, for example runsc. Empty: the default one.</summary>
    public string? Runtime { get; init; }

    /// <summary>The image of the executor itself, by digest. Inside a container it can be left out: the engine knows it.</summary>
    public string Image { get; init; } = string.Empty;

    public int MaxJobs { get; init; } = 2;

    public int MaxInputMb { get; init; } = 64;

    /// <summary>For versions of agents. Required when a recipe has updates.</summary>
    public string StateDirectory { get; init; } = string.Empty;

    public RegistryOptions Registry { get; init; } = new();

    public Dictionary<string, Recipe> Recipes { get; init; } = [];

    /// <summary>Fills in what a recipe for an API does not need to say: the executor itself asks the question.</summary>
    public ExecutorOptions Complete() => this with { Recipes = Recipes.ToDictionary(static item => item.Key, item => item.Value.Api is null ? item.Value : item.Value with { Image = Image }) };

    public IEnumerable<string> Validate()
    {
        if (!Name().IsMatch(Installation))
        {
            yield return "Installation: only small letters, digits and hyphens.";
        }

        if (!Sha256().IsMatch(TokenSha256))
        {
            yield return "TokenSha256: 64 hexadecimal digits.";
        }

        if (!Digest().IsMatch(Image))
        {
            yield return "Image: a digest is required, a tag can change.";
        }

        if (MaxJobs is < 1 or > 32 || MaxInputMb is < 1 or > 512)
        {
            yield return "MaxJobs is from 1 to 32, MaxInputMb from 1 to 512.";
        }

        if (Recipes.Values.Any(static recipe => recipe.Updates is not null) && !Path.IsPathFullyQualified(StateDirectory))
        {
            yield return "StateDirectory: a recipe with updates needs an absolute path.";
        }

        foreach (var problem in Registry.Validate())
        {
            yield return $"Registry: {problem}";
        }

        foreach (var (name, recipe) in Recipes)
        {
            foreach (var problem in recipe.Validate(name))
            {
                yield return $"Recipes:{name}: {problem}";
            }
        }
    }

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}\\z")]
    internal static partial Regex Name();

    [GeneratedRegex("^([^\\s@]+@)?sha256:[0-9a-f]{64}\\z")]
    internal static partial Regex Digest();

    [GeneratedRegex("^[0-9a-f]{64}\\z")]
    private static partial Regex Sha256();
}

/// <summary>Protocols the executor speaks itself.</summary>
internal enum ModelApi
{
    ChatCompletions,
}

internal sealed record Recipe
{
    /// <summary>Set instead of an image and a command: no program of a vendor runs, the question goes to the first path of the provider.</summary>
    public ModelApi? Api { get; init; }

    public string Image { get; init; } = string.Empty;

    /// <summary>Program and arguments. There is no shell unless the operator writes one.</summary>
    public string[] Command { get; init; } = [];

    /// <summary>
    /// Variables of the sandbox. <c>{gateway}</c> is replaced with the address of the provider as the sandbox sees it,
    /// <c>{token}</c> with a key that is valid only there and only for this job.
    /// </summary>
    public Dictionary<string, string> Environment { get; init; } = [];

    /// <summary>Null: a sandbox without any network.</summary>
    public ProviderAccess? Provider { get; init; }

    /// <summary>Null: the image above is used and nothing else.</summary>
    public UpdateOptions? Updates { get; init; }

    public int MemoryMb { get; init; } = 2048;

    public double Cpus { get; init; } = 1;

    public int Processes { get; init; } = 256;

    /// <summary>The only place where the job can write. It is in memory and counts as memory.</summary>
    public int ScratchMb { get; init; } = 256;

    public int OutputMb { get; init; } = 16;

    public int TimeoutSeconds { get; init; } = 900;

    public IEnumerable<string> Validate(string name)
    {
        if (!ExecutorOptions.Name().IsMatch(name))
        {
            yield return "the name has only small letters, digits and hyphens.";
        }

        if (!ExecutorOptions.Digest().IsMatch(Image))
        {
            yield return "Image: a digest is required, a tag can change.";
        }

        if (Api is null && Command.Length == 0)
        {
            yield return "Command is required.";
        }

        if (Api is not null && (Command.Length > 0 || Updates is not null || Provider is not { Paths.Length: 1 }))
        {
            yield return "Api needs a Provider with one path, and no Command or Updates.";
        }

        if (Api is not null && !Environment.All(static item => ModelQuestion.Accepts(item.Key, item.Value)))
        {
            yield return $"Environment: an Api knows only {ModelQuestion.TokensVariable} from 1 to {ModelQuestion.MostTokens} and {ModelQuestion.FieldVariable} with {string.Join(" or ", ModelQuestion.Fields)}.";
        }

        if (MemoryMb is < 32 or > 65536 || Cpus is < 0.1 or > 64 || Processes is < 8 or > 4096 || ScratchMb is < 1 or > 16384
            || OutputMb is < 1 or > 256 || TimeoutSeconds is < 1 or > 7200)
        {
            yield return "a limit is missing or out of range.";
        }

        if ((name == AgentProgram.OpenCode || Updates?.Program == AgentProgram.OpenCode) && Provider?.SingleCall != true)
        {
            yield return "OpenCode repeats failed calls by itself: Provider:SingleCall=true is required.";
        }

        if (Updates is not null && Provider is null)
        {
            yield return "Updates are for agents, and an agent needs a Provider.";
        }

        foreach (var problem in Updates?.Validate() ?? [])
        {
            yield return $"Updates: {problem}";
        }

        foreach (var problem in Provider?.Validate() ?? [])
        {
            yield return $"Provider: {problem}";
        }
    }
}

/// <summary>One service the sandbox can call through the gateway. The credential stays in the gateway.</summary>
internal sealed record ProviderAccess
{
    public Uri? Url { get; init; }

    /// <summary>Exact paths that can be called with POST.</summary>
    public string[] Paths { get; init; } = [];

    public string Header { get; init; } = "Authorization";

    /// <summary>Written before the credential, for example "Bearer ".</summary>
    public string Prefix { get; init; } = "Bearer ";

    /// <summary>A file on the machine of the executor.</summary>
    public string CredentialFile { get; init; } = string.Empty;

    /// <summary>The service is in the own network: a private address and plain http are allowed.</summary>
    public bool Private { get; init; }

    /// <summary>
    /// One call for one job, and a failure is passed on in a form the program does not repeat (<see cref="ProviderFailure"/>). For programs
    /// that repeat by themselves: only the queue knows about budgets and limits.
    /// </summary>
    public bool SingleCall { get; init; }

    public IEnumerable<string> Validate()
    {
        if (Url is not { IsAbsoluteUri: true, AbsolutePath: "/", Query: "", UserInfo: "" } || !(Url.Scheme == Uri.UriSchemeHttps || (Private && Url.Scheme == Uri.UriSchemeHttp)))
        {
            yield return "Url is https://host without a path.";
        }

        if (Paths.Length == 0 || Paths.Any(static path => !path.StartsWith('/') || path.Contains("..", StringComparison.Ordinal)))
        {
            yield return "Paths are required and begin with a slash.";
        }

        if (Header.Length == 0 || !Header.All(static symbol => char.IsAsciiLetterOrDigit(symbol) || symbol == '-'))
        {
            yield return "Header is the name of an HTTP header.";
        }

        if (CredentialFile.Length == 0)
        {
            yield return "CredentialFile is required.";
        }
    }
}

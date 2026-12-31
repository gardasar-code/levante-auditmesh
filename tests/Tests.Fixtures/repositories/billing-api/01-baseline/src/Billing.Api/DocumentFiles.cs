namespace Billing.Api;

public sealed class DocumentFiles(string root)
{
    public string? Read(string name)
    {
        var path = Path.Combine(root, name);
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }
}

namespace Billing.Api;

public sealed class TemplateFiles(string root)
{
    public string? Read(string name)
    {
        var path = Path.Combine(root, Path.GetFileName(name));
        return File.Exists(path) ? File.ReadAllText(path) : null;
    }
}

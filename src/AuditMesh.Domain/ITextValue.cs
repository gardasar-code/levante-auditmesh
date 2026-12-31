namespace Levante.AuditMesh.Domain;

/// <summary>A checked value that is written as plain text in JSON, in the database and in a URL.</summary>
public interface ITextValue<TSelf>
    where TSelf : struct, ITextValue<TSelf>
{
    string Value { get; }

    static abstract TSelf Parse(string value);
}

namespace Levante.AuditMesh.Domain.Graph;

/// <summary>How one repository depends on another.</summary>
public enum ContractType
{
    Nuget,
    MsbuildSdk,
    Npm,
    Http,
    Grpc,
    Kafka,
    Configuration,
}

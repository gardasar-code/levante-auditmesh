namespace Levante.AuditMesh.Host.Background;

/// <summary>Background work begins when the schema is current and the settings are stored.</summary>
internal sealed class StartupGate
{
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public bool IsOpen => _opened.Task.IsCompletedSuccessfully;

    public void Open() => _opened.TrySetResult();

    public Task WaitAsync(CancellationToken ct) => _opened.Task.WaitAsync(ct);
}

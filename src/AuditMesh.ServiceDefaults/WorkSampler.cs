using System.Diagnostics;
using OpenTelemetry.Trace;

namespace Levante.AuditMesh.ServiceDefaults;

/// <summary>
/// A trace begins with work: a request, an audit. A call to the database or to another service with nothing around it is only polling, and one
/// comes every second.
/// </summary>
/// <param name="ratio">Part of the traces that is kept.</param>
internal sealed class WorkSampler(double ratio) : Sampler
{
    private readonly TraceIdRatioBasedSampler _ratio = new(ratio);

    public override SamplingResult ShouldSample(in SamplingParameters samplingParameters) =>
        samplingParameters.Kind == ActivityKind.Client ? new SamplingResult(SamplingDecision.Drop) : _ratio.ShouldSample(samplingParameters);
}

using BelfProctor.Models;

namespace BelfProctor.Services;

/// <summary>Evaluates endpoint policy before delivering the observed event.</summary>
public sealed class SystemEventPolicyPipeline
{
    private readonly IPolicyService _policy;
    private readonly IDataTransmissionService _transmission;

    public SystemEventPolicyPipeline(IPolicyService policy, IDataTransmissionService transmission)
    {
        _policy = policy;
        _transmission = transmission;
    }

    public async Task ProcessAsync(SystemEvent systemEvent)
    {
        // A generated incident is never evaluated as a new source event.
        if (systemEvent.EventType != SystemEventType.PolicyViolation)
            await _policy.CheckPolicyViolationAsync(systemEvent);
        await _transmission.SendSystemEventAsync(systemEvent);
    }
}

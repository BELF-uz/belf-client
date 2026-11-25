using BelfProctor.Models;
using BelfProctor.Services;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Xunit;

namespace BelfProctor.UnitTests;

public class PolicyServiceTests
{
    [Fact]
    public async Task CheckPolicyViolation_SendsEvent_WhenRuleMatches()
    {
        var tempLog = Path.Combine(Path.GetTempPath(), "BelfProctor_Test_Logs_" + Guid.NewGuid());
        Directory.CreateDirectory(tempLog);

        try
        {
            var settings = Options.Create(new ProctorSettings { LogPath = tempLog });
            var dt = new StubTransmission();
            var svc = new PolicyService(new NullLogger<PolicyService>(), settings, dt);

            // Apply a policy with a simple process rule
            var policy = new SecurityPolicy
            {
                Id = "p1",
                Name = "Block cmd",
                IsActive = true,
                Rules = new List<PolicyRule>
                {
                    new PolicyRule
                    {
                        Id = "r1",
                        Type = PolicyRuleType.ProcessControl,
                        Action = PolicyAction.Block,
                        Target = "cmd.exe",
                        IsEnabled = true
                    }
                }
            };
            await svc.ApplyPolicyAsync(policy);

            var evt = new SystemEvent
            {
                Timestamp = DateTime.Now,
                EventType = SystemEventType.ProcessStarted,
                ProcessName = "cmd.exe",
                Description = "Process started"
            };

            var violated = await svc.CheckPolicyViolationAsync(evt);
            Assert.True(violated);
            Assert.Equal(1, dt.SystemEventCount);
            var incident = Assert.Single(dt.Events);
            Assert.Equal(SystemEventType.PolicyViolation, incident.EventType);
            Assert.Equal("Block", incident.AdditionalData["RequestedAction"]);
            Assert.Equal("None", incident.AdditionalData["AppliedAction"]);
            Assert.Equal("DetectionOnly", incident.AdditionalData["EnforcementStatus"]);
            Assert.False(incident.AdditionalData.ContainsKey("OriginalEvent"));
        }
        finally
        {
            try { Directory.Delete(tempLog, true); } catch { }
        }
    }

    [Fact]
    public async Task Pipeline_EvaluatesBeforeSending_AndDoesNotReevaluateGeneratedIncidents()
    {
        var transport = new StubTransmission();
        var policy = new StubPolicy(transport);
        var pipeline = new SystemEventPolicyPipeline(policy, transport);

        await pipeline.ProcessAsync(new SystemEvent { EventType = SystemEventType.ClipboardChanged });
        Assert.Equal(1, policy.EvaluationCount);
        Assert.Equal([SystemEventType.PolicyViolation, SystemEventType.ClipboardChanged],
            transport.Events.Select(e => e.EventType));

        await pipeline.ProcessAsync(new SystemEvent { EventType = SystemEventType.PolicyViolation });
        Assert.Equal(1, policy.EvaluationCount);
        Assert.Equal(3, transport.SystemEventCount);
    }

    private sealed class StubPolicy(StubTransmission transmission) : IPolicyService
    {
        public int EvaluationCount { get; private set; }
        public Task LoadPoliciesAsync() => Task.CompletedTask;
        public Task UpdatePoliciesFromServerAsync() => Task.CompletedTask;
        public Task<List<SecurityPolicy>> GetActivePoliciesAsync() => Task.FromResult(new List<SecurityPolicy>());
        public Task ApplyPolicyAsync(SecurityPolicy policy) => Task.CompletedTask;
        public async Task<bool> CheckPolicyViolationAsync(SystemEvent systemEvent)
        {
            EvaluationCount++;
            await transmission.SendSystemEventAsync(new SystemEvent { EventType = SystemEventType.PolicyViolation });
            return true;
        }
    }

    private class StubTransmission : IDataTransmissionService
    {
        public int SystemEventCount { get; private set; }
        public List<SystemEvent> Events { get; } = new();
        public Task SendScreenshotAsync(string filePath, WorkScreenshotMetadata? metadata = null) => Task.CompletedTask;
        public Task SendSystemEventAsync(SystemEvent systemEvent) { SystemEventCount++; Events.Add(systemEvent); return Task.CompletedTask; }
        public Task SendWorkEventsAsync(IEnumerable<WorkEventEnvelope> events) => Task.CompletedTask;
        public Task<bool> SendHeartbeatAsync() => Task.FromResult(true);
        public Task<byte[]> DownloadPolicyAsync(string policyId) => Task.FromResult(Array.Empty<byte>());
        public Task SendReportAsync(string reportPath) => Task.CompletedTask;
        public Task SendCommandResultJsonAsync(string commandId, byte[] jsonBytes) => Task.CompletedTask;
        public Task SendCommandResultFileAsync(string commandId, string filePath) => Task.CompletedTask;
        public Task SendActivityAsync(bool isActive, long activeMilliseconds, long inactiveMilliseconds) => Task.CompletedTask;
        public Task SendClientLogChunkAsync(string fileName, string text) => Task.CompletedTask;
        public Task SendPcSessionEventAsync(string kind, DateTime utcTimestamp, string bootId) => Task.CompletedTask;
        public Task SendBrowserActivityAsync(IReadOnlyList<BelfProctor.Models.BrowserVisit> visits) => Task.CompletedTask;
        public event Action? HeartbeatSucceeded { add { } remove { } }
    }
}

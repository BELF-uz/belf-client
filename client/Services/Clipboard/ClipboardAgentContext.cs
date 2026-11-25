using System.Runtime.InteropServices;
using System.Windows.Forms;
using BelfProctor.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BelfProctor.Services.Clipboard;

/// <summary>Interactive-session observer. It never requests clipboard contents.</summary>
public sealed class ClipboardAgentContext : ApplicationContext
{
    private readonly DataTransmissionService _transmission;
    private readonly ClipboardWindow _window;

    public ClipboardAgentContext(ProctorSettings settings)
    {
        _transmission = new DataTransmissionService(NullLogger<DataTransmissionService>.Instance, Options.Create(settings));
        try
        {
            var policy = new PolicyService(NullLogger<PolicyService>.Instance, Options.Create(settings), _transmission);
            policy.LoadPoliciesAsync().GetAwaiter().GetResult();
            _window = new ClipboardWindow(new SystemEventPolicyPipeline(policy, _transmission));
        }
        catch { _transmission.Dispose(); throw; }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _window.Dispose();
            _transmission.Dispose();
        }
        base.Dispose(disposing);
    }

    private sealed class ClipboardWindow : NativeWindow, IDisposable
    {
        private const int WmClipboardUpdate = 0x031D;
        private readonly SystemEventPolicyPipeline _pipeline;
        private uint _lastSequence;

        public ClipboardWindow(SystemEventPolicyPipeline pipeline)
        {
            _pipeline = pipeline;
            CreateHandle(new CreateParams { Caption = "BELF Clipboard Metadata", Parent = new IntPtr(-3) });
            if (!AddClipboardFormatListener(Handle))
            {
                DestroyHandle();
                throw new InvalidOperationException("Windows clipboard notifications are unavailable.");
            }
            _lastSequence = GetClipboardSequenceNumber();
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == WmClipboardUpdate)
            {
                var sequence = GetClipboardSequenceNumber();
                if (sequence != 0 && sequence != _lastSequence)
                {
                    _lastSequence = sequence;
                    var format = ClipboardFormatMetadata.ReadCurrentFormat();
                    if (format is not null)
                    {
                        _ = _pipeline.ProcessAsync(new SystemEvent
                        {
                            Timestamp = DateTime.UtcNow,
                            EventType = SystemEventType.ClipboardChanged,
                            Description = "Clipboard format changed",
                            AdditionalData = new Dictionary<string, object>
                            {
                                ["Format"] = format,
                                ["Observation"] = "ChangeOnly",
                                ["Sequence"] = sequence
                            }
                        });
                    }
                }
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            if (Handle == IntPtr.Zero) return;
            RemoveClipboardFormatListener(Handle);
            DestroyHandle();
        }

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AddClipboardFormatListener(IntPtr window);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool RemoveClipboardFormatListener(IntPtr window);

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();
    }
}

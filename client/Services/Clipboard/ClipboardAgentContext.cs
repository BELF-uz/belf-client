using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.InteropServices;
using BelfProctor.Models;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace BelfProctor.Services.Clipboard;

/// <summary>
/// Interactive-session clipboard observer implemented directly on the Win32
/// message loop so the Native AOT agent does not depend on Windows Forms.
/// Clipboard contents are never read; only format metadata is reported.
/// </summary>
public sealed class ClipboardAgentContext : IDisposable
{
    private readonly DataTransmissionService _transmission;
    private readonly ClipboardWindow _window;

    public ClipboardAgentContext(ProctorSettings settings)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Clipboard metadata monitoring is currently available only on Windows.");
        _transmission = new DataTransmissionService(NullLogger<DataTransmissionService>.Instance, Options.Create(settings));
        try
        {
            var policy = new PolicyService(NullLogger<PolicyService>.Instance, Options.Create(settings), _transmission);
            policy.LoadPoliciesAsync().GetAwaiter().GetResult();
            _window = new ClipboardWindow(new SystemEventPolicyPipeline(policy, _transmission));
        }
        catch
        {
            _transmission.Dispose();
            throw;
        }
    }

    public void Run() => _window.Run();

    public void Dispose()
    {
        _window.Dispose();
        _transmission.Dispose();
    }

    private sealed class ClipboardWindow : IDisposable
    {
        private const uint WmClipboardUpdate = 0x031D;
        private const uint WmDestroy = 0x0002;
        private static readonly IntPtr HwndMessage = new(-3);
        private static readonly ConcurrentDictionary<IntPtr, ClipboardWindow> Windows = new();
        private static readonly WindowProc Callback = WindowProcedure;

        private readonly SystemEventPolicyPipeline _pipeline;
        private readonly string _className = $"BELF.Clipboard.{Environment.ProcessId}";
        private readonly IntPtr _module;
        private IntPtr _handle;
        private uint _lastSequence;

        public ClipboardWindow(SystemEventPolicyPipeline pipeline)
        {
            _pipeline = pipeline;
            _module = GetModuleHandle(null);
            var windowClass = new WindowClass
            {
                Size = (uint)Marshal.SizeOf<WindowClass>(),
                Instance = _module,
                ClassName = _className,
                WindowProcedure = Marshal.GetFunctionPointerForDelegate(Callback),
            };
            if (RegisterClassEx(ref windowClass) == 0)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось зарегистрировать окно наблюдения за буфером обмена.");

            _handle = CreateWindowEx(0, _className, "BELF Clipboard Metadata", 0,
                0, 0, 0, 0, HwndMessage, IntPtr.Zero, _module, IntPtr.Zero);
            if (_handle == IntPtr.Zero)
            {
                UnregisterClass(_className, _module);
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Не удалось создать окно наблюдения за буфером обмена.");
            }
            Windows[_handle] = this;
            if (!AddClipboardFormatListener(_handle))
            {
                Dispose();
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Уведомления буфера обмена недоступны.");
            }
            _lastSequence = GetClipboardSequenceNumber();
        }

        public void Run()
        {
            while (GetMessage(out var message, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref message);
                DispatchMessage(ref message);
            }
        }

        private void OnClipboardChanged()
        {
            var sequence = GetClipboardSequenceNumber();
            if (sequence == 0 || sequence == _lastSequence) return;
            _lastSequence = sequence;
            var format = ClipboardFormatMetadata.ReadCurrentFormat();
            if (format is null) return;
            _ = _pipeline.ProcessAsync(new SystemEvent
            {
                Timestamp = DateTime.UtcNow,
                EventType = SystemEventType.ClipboardChanged,
                Description = "Clipboard format changed",
                AdditionalData = new Dictionary<string, object>
                {
                    ["Format"] = format,
                    ["Observation"] = "ChangeOnly",
                    ["Sequence"] = sequence,
                },
            });
        }

        private static IntPtr WindowProcedure(IntPtr window, uint message, IntPtr wParam, IntPtr lParam)
        {
            if (Windows.TryGetValue(window, out var owner))
            {
                if (message == WmClipboardUpdate) owner.OnClipboardChanged();
                if (message == WmDestroy)
                {
                    Windows.TryRemove(window, out _);
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                }
            }
            return DefWindowProc(window, message, wParam, lParam);
        }

        public void Dispose()
        {
            var handle = Interlocked.Exchange(ref _handle, IntPtr.Zero);
            if (handle != IntPtr.Zero)
            {
                RemoveClipboardFormatListener(handle);
                Windows.TryRemove(handle, out _);
                DestroyWindow(handle);
            }
            UnregisterClass(_className, _module);
        }

        [UnmanagedFunctionPointer(CallingConvention.Winapi)]
        private delegate IntPtr WindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WindowClass
        {
            public uint Size;
            public uint Style;
            public IntPtr WindowProcedure;
            public int ClassExtra;
            public int WindowExtra;
            public IntPtr Instance;
            public IntPtr Icon;
            public IntPtr Cursor;
            public IntPtr Background;
            public string? MenuName;
            public string ClassName;
            public IntPtr SmallIcon;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativeMessage
        {
            public IntPtr Window;
            public uint Message;
            public UIntPtr WParam;
            public IntPtr LParam;
            public uint Time;
            public int X;
            public int Y;
            public uint Private;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string? moduleName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern ushort RegisterClassEx(ref WindowClass windowClass);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool UnregisterClass(string className, IntPtr instance);

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr CreateWindowEx(uint extendedStyle, string className, string windowName,
            uint style, int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr parameter);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool DestroyWindow(IntPtr window);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr DefWindowProc(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern int GetMessage(out NativeMessage message, IntPtr window, uint minMessage, uint maxMessage);

        [DllImport("user32.dll")]
        private static extern bool TranslateMessage(ref NativeMessage message);

        [DllImport("user32.dll")]
        private static extern IntPtr DispatchMessage(ref NativeMessage message);

        [DllImport("user32.dll")]
        private static extern void PostQuitMessage(int exitCode);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool AddClipboardFormatListener(IntPtr window);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RemoveClipboardFormatListener(IntPtr window);

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();
    }
}

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.Services;

public sealed class InputHookService : IDisposable
{
    private const int WhKeyboardLl = 13;
    private const int WhMouseLl = 14;
    private const int WmKeyDown = 0x0100;
    private const int WmSysKeyDown = 0x0104;
    private const int WmLButtonDown = 0x0201;
    private const int WmRButtonDown = 0x0204;
    private const int WmMButtonDown = 0x0207;
    private const int WmXButtonDown = 0x020B;

    private readonly object _gate = new();
    private readonly LowLevelKeyboardProc _keyboardProc;
    private readonly LowLevelMouseProc _mouseProc;
    private IntPtr _keyboardHook;
    private IntPtr _mouseHook;
    private InputSnapshot? _latest;

    public InputHookService()
    {
        _keyboardProc = KeyboardHookCallback;
        _mouseProc = MouseHookCallback;
    }

    public void Start()
    {
        if (_keyboardHook != IntPtr.Zero || _mouseHook != IntPtr.Zero)
        {
            return;
        }

        lock (_gate)
        {
            _latest = null;
        }

        var module = GetModuleHandle(null);
        _keyboardHook = SetWindowsHookEx(WhKeyboardLl, _keyboardProc, module, 0);
        if (_keyboardHook == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "The global keyboard hook could not be installed.");
        }

        _mouseHook = SetWindowsHookEx(WhMouseLl, _mouseProc, module, 0);
        if (_mouseHook == IntPtr.Zero)
        {
            var error = Marshal.GetLastWin32Error();
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
            throw new Win32Exception(error, "The global pointer hook could not be installed.");
        }
    }

    public void Stop()
    {
        if (_keyboardHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_keyboardHook);
            _keyboardHook = IntPtr.Zero;
        }

        if (_mouseHook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_mouseHook);
            _mouseHook = IntPtr.Zero;
        }
    }

    public InputSnapshot? GetRecent(TimeSpan maximumAge)
    {
        lock (_gate)
        {
            if (_latest is null || DateTimeOffset.Now - _latest.Timestamp > maximumAge)
            {
                return null;
            }

            return _latest;
        }
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && (wParam == (IntPtr)WmKeyDown || wParam == (IntPtr)WmSysKeyDown))
        {
            var data = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            var key = KeyInterop.KeyFromVirtualKey((int)data.VkCode);
            var details = BuildKeyDescription(key);
            QueueSnapshot("keydown", details, null);
        }

        return CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var eventName = wParam.ToInt32() switch
            {
                WmLButtonDown => "click",
                WmRButtonDown => "contextmenu",
                WmMButtonDown => "auxclick",
                WmXButtonDown => "auxclick",
                _ => ""
            };

            if (eventName.Length > 0)
            {
                var data = Marshal.PtrToStructure<MsLlHookStruct>(lParam);
                QueueSnapshot(eventName, $"Pointer at {data.Point.X},{data.Point.Y}", data.Point);
            }
        }

        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void QueueSnapshot(string eventName, string details, PointStruct? point)
    {
        var timestamp = DateTimeOffset.Now;
        Task.Run(() =>
        {
            var elementDescription = ResolveElementDescription(point);
            lock (_gate)
            {
                if (_latest is null || timestamp >= _latest.Timestamp)
                {
                    _latest = new InputSnapshot
                    {
                        Timestamp = timestamp,
                        EventName = eventName,
                        Details = details,
                        ElementDescription = elementDescription
                    };
                }
            }
        });
    }

    private static string ResolveElementDescription(PointStruct? point)
    {
        try
        {
            var element = point is null
                ? AutomationElement.FocusedElement
                : AutomationElement.FromPoint(new Point(point.Value.X, point.Value.Y));

            if (element is null)
            {
                return "";
            }

            var name = SafeCurrent(() => element.Current.Name);
            var controlType = SafeCurrent(() => element.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""));
            var automationId = SafeCurrent(() => element.Current.AutomationId);
            var parts = new[]
            {
                name,
                controlType,
                automationId.Length > 0 ? $"AutomationId={automationId}" : ""
            }.Where(value => value.Length > 0);
            return string.Join(" | ", parts);
        }
        catch
        {
            return "";
        }
    }

    private static string BuildKeyDescription(Key key)
    {
        var builder = new StringBuilder();
        if (IsDown(0x11)) builder.Append("Ctrl+");
        if (IsDown(0x12)) builder.Append("Alt+");
        if (IsDown(0x10)) builder.Append("Shift+");
        if (IsDown(0x5B) || IsDown(0x5C)) builder.Append("Windows+");
        builder.Append(key == Key.None ? "Unknown" : key.ToString());
        return builder.ToString();
    }

    private static bool IsDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    private static string SafeCurrent(Func<string> getter)
    {
        try
        {
            return getter() ?? "";
        }
        catch
        {
            return "";
        }
    }

    public void Dispose()
    {
        Stop();
        GC.SuppressFinalize(this);
    }

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint VkCode;
        public uint ScanCode;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MsLlHookStruct
    {
        public PointStruct Point;
        public uint MouseData;
        public uint Flags;
        public uint Time;
        public UIntPtr ExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc callback, IntPtr module, uint threadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hook);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hook, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);
}

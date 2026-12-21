using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CopyApp.Platform;

/// <summary>
/// Monitors global mouse drag / double-click selections and Shift+navigation / Ctrl+A keyboard selections,
/// firing <see cref="SelectionReady"/> after the user-configured debounce delay.
/// </summary>
public sealed class GlobalSelectionMonitor : IDisposable
{
    private const int DragThresholdPx = 5;
    private const long DoubleClickMaxMs = 500;
    private const int DoubleClickMaxDistancePx = 8;

    private readonly Func<int> _getDelayMs;
    private readonly Func<bool> _isEnabled;
    private readonly NativeMethods.LowLevelHookProc _mouseProc;
    private readonly NativeMethods.LowLevelHookProc _keyboardProc;
    private readonly object _timerLock = new();

    private IntPtr _mouseHookHandle = IntPtr.Zero;
    private IntPtr _keyboardHookHandle = IntPtr.Zero;
    private CancellationTokenSource? _debounceCts;

    private bool _isMouseDown;
    private NativeMethods.POINT _mouseDownPoint;
    private long _lastClickTickMs;
    private NativeMethods.POINT _lastClickPoint;
    private bool _disposed;

    public event EventHandler? SelectionReady;

    public GlobalSelectionMonitor(Func<int> getDelayMs, Func<bool> isEnabled)
    {
        _getDelayMs = getDelayMs;
        _isEnabled = isEnabled;
        _mouseProc = MouseHookCallback;
        _keyboardProc = KeyboardHookCallback;
    }

    public void Start()
    {
        if (_mouseHookHandle != IntPtr.Zero || _keyboardHookHandle != IntPtr.Zero)
        {
            return;
        }

        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        var moduleHandle = NativeMethods.GetModuleHandle(curModule?.ModuleName);

        _mouseHookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
        _keyboardHookHandle = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);
    }

    public void Stop()
    {
        CancelPendingDebounce();

        if (_mouseHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_mouseHookHandle);
            _mouseHookHandle = IntPtr.Zero;
        }

        if (_keyboardHookHandle != IntPtr.Zero)
        {
            NativeMethods.UnhookWindowsHookEx(_keyboardHookHandle);
            _keyboardHookHandle = IntPtr.Zero;
        }
    }

    private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _isEnabled())
        {
            var msg = (int)wParam;
            var hookStruct = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);

            if ((hookStruct.flags & NativeMethods.LLMHF_INJECTED) == 0)
            {
                if (msg == NativeMethods.WM_LBUTTONDOWN)
                {
                    _isMouseDown = true;
                    _mouseDownPoint = hookStruct.pt;
                    CancelPendingDebounce();
                }
                else if (msg == NativeMethods.WM_LBUTTONUP && _isMouseDown)
                {
                    _isMouseDown = false;
                    var dx = Math.Abs(hookStruct.pt.X - _mouseDownPoint.X);
                    var dy = Math.Abs(hookStruct.pt.Y - _mouseDownPoint.Y);
                    var nowTick = Environment.TickCount64;

                    var isDrag = dx >= DragThresholdPx || dy >= DragThresholdPx;
                    var isMultiClick = (nowTick - _lastClickTickMs) <= DoubleClickMaxMs &&
                                       Math.Abs(hookStruct.pt.X - _lastClickPoint.X) <= DoubleClickMaxDistancePx &&
                                       Math.Abs(hookStruct.pt.Y - _lastClickPoint.Y) <= DoubleClickMaxDistancePx;

                    _lastClickTickMs = nowTick;
                    _lastClickPoint = hookStruct.pt;

                    if (isDrag || isMultiClick)
                    {
                        ScheduleSelectionTrigger();
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_mouseHookHandle, nCode, wParam, lParam);
    }

    private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _isEnabled())
        {
            var msg = (int)wParam;
            if (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP)
            {
                var hookStruct = Marshal.PtrToStructure<NativeMethods.KBDLLHOOKSTRUCT>(lParam);
                if ((hookStruct.flags & NativeMethods.LLKHF_INJECTED) == 0)
                {
                    var vk = (ushort)hookStruct.vkCode;
                    var shiftDown = NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT);
                    var ctrlDown = NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL);

                    var isNavKey = vk is NativeMethods.VK_LEFT or NativeMethods.VK_RIGHT
                        or NativeMethods.VK_UP or NativeMethods.VK_DOWN
                        or NativeMethods.VK_HOME or NativeMethods.VK_END
                        or NativeMethods.VK_PRIOR or NativeMethods.VK_NEXT;

                    if ((shiftDown && isNavKey) || (ctrlDown && vk == NativeMethods.VK_A))
                    {
                        ScheduleSelectionTrigger();
                    }
                }
            }
        }

        return NativeMethods.CallNextHookEx(_keyboardHookHandle, nCode, wParam, lParam);
    }

    private void ScheduleSelectionTrigger()
    {
        var delayMs = Math.Clamp(_getDelayMs(), 100, 5000);
        CancellationTokenSource cts;

        lock (_timerLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = new CancellationTokenSource();
            cts = _debounceCts;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(delayMs, cts.Token).ConfigureAwait(false);
                if (!cts.IsCancellationRequested && _isEnabled())
                {
                    SelectionReady?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (OperationCanceledException)
            {
            }
        });
    }

    private void CancelPendingDebounce()
    {
        lock (_timerLock)
        {
            _debounceCts?.Cancel();
            _debounceCts?.Dispose();
            _debounceCts = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Stop();
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using CopyApp.Core.Models;
using CopyApp.Core.Services;
using Interop.UIAutomationClient;

namespace CopyApp.Platform;

public sealed record CapturedSelection(
    string Text,
    string ProcessName,
    string AppDisplayName,
    string WindowTitle,
    bool CapturedViaUiAutomation);

/// <summary>
/// Hybrid selection capture:
/// 1) Inspects foreground app against White/Black list before touching anything.
/// 2) Queries Windows UI Automation for IsPassword check and TextPattern.GetSelection().
/// 3) Falls back to safe Ctrl+C SendInput (skipping protected terminals when configured),
///    and immediately restores the previous clipboard if the captured text matches any Exclusion rule.
/// </summary>
public sealed class HybridTextCaptureService
{
    private static readonly HashSet<string> ProtectedTerminalProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "windowsterminal", "cmd", "powershell", "pwsh", "conhost",
        "mintty", "alacritty", "wezterm-gui", "hyper", "tabby", "git-bash"
    };

    private readonly SelectionDecisionEngine _decisionEngine;
    private readonly SemaphoreSlim _captureGate = new(1, 1);

    public HybridTextCaptureService(SelectionDecisionEngine decisionEngine)
    {
        _decisionEngine = decisionEngine;
    }

    public async Task<CapturedSelection?> TryCaptureAsync(
        IReadOnlyCollection<AppRule> appRules,
        IReadOnlyCollection<ExclusionRule> exclusionRules,
        AppSettings settings,
        CancellationToken cancellationToken = default)
    {
        if (!await _captureGate.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            var foreground = GetForegroundWindowInfo();
            if (foreground is null)
            {
                return null;
            }

            var appEval = _decisionEngine.CanCaptureFromApp(foreground.ProcessName, appRules, settings);
            if (!appEval.IsAllowed)
            {
                return null;
            }

            // Step 1: Non-invasive UI Automation check (password detection + TextPattern selection).
            var uiaResult = TryReadViaUiAutomation();
            if (uiaResult.IsPassword && settings.BlockPasswordFields)
            {
                return null;
            }

            if (!string.IsNullOrWhiteSpace(uiaResult.SelectedText))
            {
                var decision = _decisionEngine.EvaluateCapturedText(
                    foreground.ProcessName,
                    uiaResult.SelectedText,
                    uiaResult.IsPassword,
                    appRules,
                    exclusionRules,
                    settings);

                if (!decision.ShouldCopy)
                {
                    return null;
                }

                Win32ClipboardHelper.TrySetText(uiaResult.SelectedText);
                return new CapturedSelection(
                    uiaResult.SelectedText,
                    foreground.ProcessName,
                    foreground.AppDisplayName,
                    foreground.WindowTitle,
                    CapturedViaUiAutomation: true);
            }

            // Step 2: Safe Ctrl+C fallback (skipping terminals if TerminalUiaOnly is enabled).
            if (settings.TerminalUiaOnly && ProtectedTerminalProcesses.Contains(foreground.ProcessName))
            {
                return null;
            }

            // Do not inject Ctrl+C while user is still holding modifier keys.
            if (NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_MENU) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_LWIN) ||
                NativeMethods.IsKeyDown(NativeMethods.VK_RWIN))
            {
                return null;
            }

            var previousClipboardText = Win32ClipboardHelper.TryGetText();
            var seqBefore = Win32ClipboardHelper.GetSequenceNumber();

            SendCtrlC();

            var clipboardChanged = false;
            for (var i = 0; i < 12; i++)
            {
                await Task.Delay(15, cancellationToken).ConfigureAwait(false);
                if (Win32ClipboardHelper.GetSequenceNumber() != seqBefore)
                {
                    clipboardChanged = true;
                    break;
                }
            }

            if (!clipboardChanged)
            {
                return null;
            }

            var capturedText = Win32ClipboardHelper.TryGetText();
            if (string.IsNullOrWhiteSpace(capturedText))
            {
                return null;
            }

            var fallbackDecision = _decisionEngine.EvaluateCapturedText(
                foreground.ProcessName,
                capturedText,
                isPasswordField: false,
                appRules,
                exclusionRules,
                settings);

            if (!fallbackDecision.ShouldCopy)
            {
                // Strict "no exceptions" guarantee: restore previous clipboard immediately!
                if (previousClipboardText is not null)
                {
                    Win32ClipboardHelper.TrySetText(previousClipboardText);
                }
                else
                {
                    Win32ClipboardHelper.TryClear();
                }

                return null;
            }

            return new CapturedSelection(
                capturedText,
                foreground.ProcessName,
                foreground.AppDisplayName,
                foreground.WindowTitle,
                CapturedViaUiAutomation: false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch
        {
            return null;
        }
        finally
        {
            _captureGate.Release();
        }
    }

    private sealed record ForegroundInfo(string ProcessName, string AppDisplayName, string WindowTitle);

    private static ForegroundInfo? GetForegroundWindowInfo()
    {
        var hwnd = NativeMethods.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
        {
            return null;
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
        if (pid == 0)
        {
            return null;
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            var procName = AppListEvaluator.NormalizeProcessName(proc.ProcessName);
            var displayName = proc.ProcessName;
            try
            {
                var desc = proc.MainModule?.FileVersionInfo?.FileDescription;
                if (!string.IsNullOrWhiteSpace(desc))
                {
                    displayName = desc.Trim();
                }
            }
            catch
            {
                // Elevated processes may block MainModule access.
            }

            var titleLen = NativeMethods.GetWindowTextLength(hwnd);
            var title = string.Empty;
            if (titleLen > 0)
            {
                var sb = new StringBuilder(titleLen + 1);
                _ = NativeMethods.GetWindowText(hwnd, sb, sb.Capacity);
                title = sb.ToString();
            }

            return new ForegroundInfo(procName, displayName, title);
        }
        catch
        {
            return null;
        }
    }

    private sealed record UiAutomationReadResult(bool IsPassword, string? SelectedText);

    private static UiAutomationReadResult TryReadViaUiAutomation()
    {
        IUIAutomation? automation = null;
        IUIAutomationElement? focused = null;
        try
        {
            automation = new CUIAutomation8();
            focused = automation.GetFocusedElement();
            if (focused is null)
            {
                return new UiAutomationReadResult(false, null);
            }

            var isPassword = focused.CurrentIsPassword != 0;
            if (isPassword)
            {
                return new UiAutomationReadResult(true, null);
            }

            // UIA_TextPatternId = 10014
            var patternObj = focused.GetCurrentPattern(10014);
            if (patternObj is IUIAutomationTextPattern textPattern)
            {
                var ranges = textPattern.GetSelection();
                if (ranges is not null && ranges.Length > 0)
                {
                    var sb = new StringBuilder();
                    for (var i = 0; i < ranges.Length; i++)
                    {
                        var range = ranges.GetElement(i);
                        var chunk = range?.GetText(-1);
                        if (!string.IsNullOrEmpty(chunk))
                        {
                            if (sb.Length > 0)
                            {
                                sb.AppendLine();
                            }
                            sb.Append(chunk);
                        }
                    }

                    var selected = sb.ToString();
                    if (!string.IsNullOrWhiteSpace(selected))
                    {
                        return new UiAutomationReadResult(false, selected);
                    }
                }
            }

            return new UiAutomationReadResult(false, null);
        }
        catch
        {
            return new UiAutomationReadResult(false, null);
        }
        finally
        {
            if (focused is not null && Marshal.IsComObject(focused))
            {
                Marshal.ReleaseComObject(focused);
            }
            if (automation is not null && Marshal.IsComObject(automation))
            {
                Marshal.ReleaseComObject(automation);
            }
        }
    }

    private static void SendCtrlC()
    {
        var inputs = new NativeMethods.INPUT[]
        {
            CreateKeyInput(NativeMethods.VK_CONTROL, keyUp: false),
            CreateKeyInput(NativeMethods.VK_C, keyUp: false),
            CreateKeyInput(NativeMethods.VK_C, keyUp: true),
            CreateKeyInput(NativeMethods.VK_CONTROL, keyUp: true)
        };

        _ = NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
    }

    private static NativeMethods.INPUT CreateKeyInput(ushort vk, bool keyUp)
    {
        return new NativeMethods.INPUT
        {
            type = NativeMethods.INPUT_KEYBOARD,
            U = new NativeMethods.INPUTUNION
            {
                ki = new NativeMethods.KEYBDINPUT
                {
                    wVk = vk,
                    wScan = 0,
                    dwFlags = keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0,
                    time = 0,
                    dwExtraInfo = IntPtr.Zero
                }
            }
        };
    }
}

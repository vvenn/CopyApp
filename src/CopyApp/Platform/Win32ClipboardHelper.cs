using System.Runtime.InteropServices;

namespace CopyApp.Platform;

/// <summary>
/// Thread-safe Win32 clipboard helper that works reliably even when the WinUI window is hidden in the system tray.
/// </summary>
public static class Win32ClipboardHelper
{
    private const int MaxRetries = 10;
    private const int RetryDelayMs = 15;

    public static uint GetSequenceNumber() => NativeMethods.GetClipboardSequenceNumber();

    public static string? TryGetText()
    {
        for (var attempt = 0; attempt < MaxRetries; attempt++)
        {
            if (!NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                Thread.Sleep(RetryDelayMs);
                continue;
            }

            try
            {
                if (!NativeMethods.IsClipboardFormatAvailable(NativeMethods.CF_UNICODETEXT))
                {
                    return null;
                }

                var handle = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
                if (handle == IntPtr.Zero)
                {
                    return null;
                }

                var ptr = NativeMethods.GlobalLock(handle);
                if (ptr == IntPtr.Zero)
                {
                    return null;
                }

                try
                {
                    return Marshal.PtrToStringUni(ptr);
                }
                finally
                {
                    NativeMethods.GlobalUnlock(handle);
                }
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }

        return null;
    }

    public static bool TrySetText(string text)
    {
        if (text is null)
        {
            return false;
        }

        for (var attempt = 0; attempt < MaxRetries; attempt++)
        {
            if (!NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                Thread.Sleep(RetryDelayMs);
                continue;
            }

            try
            {
                NativeMethods.EmptyClipboard();
                var byteCount = (text.Length + 1) * 2;
                var hGlobal = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, (UIntPtr)byteCount);
                if (hGlobal == IntPtr.Zero)
                {
                    return false;
                }

                var targetPtr = NativeMethods.GlobalLock(hGlobal);
                if (targetPtr == IntPtr.Zero)
                {
                    NativeMethods.GlobalFree(hGlobal);
                    return false;
                }

                try
                {
                    var chars = text.ToCharArray();
                    Marshal.Copy(chars, 0, targetPtr, chars.Length);
                    Marshal.WriteInt16(targetPtr, chars.Length * 2, 0);
                }
                finally
                {
                    NativeMethods.GlobalUnlock(hGlobal);
                }

                if (NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, hGlobal) == IntPtr.Zero)
                {
                    NativeMethods.GlobalFree(hGlobal);
                    return false;
                }

                return true;
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }

        return false;
    }

    public static bool TryClear()
    {
        for (var attempt = 0; attempt < MaxRetries; attempt++)
        {
            if (!NativeMethods.OpenClipboard(IntPtr.Zero))
            {
                Thread.Sleep(RetryDelayMs);
                continue;
            }

            try
            {
                return NativeMethods.EmptyClipboard();
            }
            finally
            {
                NativeMethods.CloseClipboard();
            }
        }

        return false;
    }
}

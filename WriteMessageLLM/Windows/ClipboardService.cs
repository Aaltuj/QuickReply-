using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace WriteMessageLLM.Windows;

internal static partial class ClipboardService
{
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0002;

    public static void SetText(string text)
    {
        if (!TryOpenClipboard())
        {
            throw new Win32Exception(
                Marshal.GetLastWin32Error(),
                "The Windows clipboard is busy. Try copying again.");
        }

        nint memory = nint.Zero;
        try
        {
            if (!EmptyClipboard())
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            int byteCount = checked((text.Length + 1) * sizeof(char));
            memory = GlobalAlloc(GmemMoveable, (nuint)byteCount);
            if (memory == nint.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            nint destination = GlobalLock(memory);
            if (destination == nint.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            try
            {
                Marshal.Copy(text.ToCharArray(), 0, destination, text.Length);
                Marshal.WriteInt16(destination, text.Length * sizeof(char), 0);
            }
            finally
            {
                _ = GlobalUnlock(memory);
            }

            if (SetClipboardData(CfUnicodeText, memory) == nint.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error());
            }

            // Windows owns the memory after SetClipboardData succeeds.
            memory = nint.Zero;
        }
        finally
        {
            if (memory != nint.Zero)
            {
                _ = GlobalFree(memory);
            }

            _ = CloseClipboard();
        }
    }

    private static bool TryOpenClipboard()
    {
        for (int attempt = 0; attempt < 5; attempt++)
        {
            if (OpenClipboard(nint.Zero))
            {
                return true;
            }

            Thread.Sleep(25);
        }

        return false;
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenClipboard(nint newOwner);

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool EmptyClipboard();

    [LibraryImport("user32.dll", SetLastError = true)]
    private static partial nint SetClipboardData(uint format, nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalAlloc(uint flags, nuint bytes);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalLock(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalUnlock(nint memory);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint GlobalFree(nint memory);
}

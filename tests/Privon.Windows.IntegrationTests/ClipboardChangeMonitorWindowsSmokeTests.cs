using Privon.Windows;

namespace Privon.Windows.IntegrationTests;

// Phase 3A.4 STEP2 -- the one test in this project that touches real Win32 APIs
// (Win32ClipboardMonitorNative, not the fake). Verifies only that a real message-only window
// can be created and registered as a clipboard format listener, and cleanly torn down -- it
// never calls OpenClipboard/GetClipboardData/SetClipboardData (not implemented yet) and never
// reads or mutates the actual system clipboard content. Kept in its own collection so it never
// runs concurrently with another real-listener test, per the Phase 3A.4 STEP1 report's
// TEST_STRATEGY finding (global clipboard/listener resources are not parallel-safe).
[Collection(nameof(WindowsSmokeCollection))]
public class ClipboardChangeMonitorWindowsSmokeTests
{
    [Fact]
    public void RealWin32_StartThenStop_SucceedsWithoutTouchingClipboardContent()
    {
        var monitor = new ClipboardChangeMonitor();

        monitor.Start();
        monitor.Stop();
    }

    // 0.6.0: "empty" as Windows itself counts it. This one does write the real clipboard (synthetic text), so it runs only where the native tier runs.
    [Fact]
    public void RealWin32_AnEmptiedClipboardIsSeenAsEmpty_AndOneWithTextIsNot()
    {
        // SetClipboardData needs an owning window: a message-only one, as the monitor uses.
        var windows = new Win32ClipboardMonitorNative();
        const string className = "PrivonSmokeEmptyClipboard";
        Assert.True(windows.RegisterWindowClass(className, out _));
        Assert.True(windows.CreateMessageOnlyWindow(className, out nint window, out _));
        var native = new Win32ClipboardTextNative();
        Assert.True(native.OpenClipboard(window, out _));
        try
        {
            Assert.True(native.EmptyClipboard(out _));
            Assert.True(native.IsClipboardEmpty());
            Assert.True(native.TryRegisterFormat("PRIVON.SmokeFormat", out uint format, out _));
            var bytes = "synthetic"u8.ToArray();
            Assert.True(native.TryGlobalAlloc((nuint)bytes.Length, out nint handle, out _));
            Assert.True(native.TrySetClipboardData(format, handle, out _));
        }
        finally
        {
            native.CloseClipboard(out _);
        }

        Assert.True(native.OpenClipboard(window, out _));
        try
        {
            Assert.False(native.IsClipboardEmpty());
            native.EmptyClipboard(out _);
        }
        finally
        {
            native.CloseClipboard(out _);
            windows.DestroyWindow(window, out _);
            windows.UnregisterWindowClass(className, out _);
        }
    }
}

[CollectionDefinition(nameof(WindowsSmokeCollection))]
public class WindowsSmokeCollection;

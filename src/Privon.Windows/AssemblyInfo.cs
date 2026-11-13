using System.Runtime.CompilerServices;

// Phase 3A.4 STEP2 test seam: exposes the internal IClipboardMonitorNative abstraction and its
// fake implementations to the Windows integration test project only. No public production API
// is widened for testing purposes -- see IClipboardMonitorNative.cs.
[assembly: InternalsVisibleTo("Privon.Windows.IntegrationTests")]

// 041-JP-TRIGGER-32 (A+ isolated integration tests): the App test project may construct the REAL ClipboardChangeMonitor over the existing fake
// natives (the internal constructor and the internal native interfaces), so the real CAS / write / rollback / read-back code runs under the real
// App coordinator without any Win32 call. A test-assembly grant only: no member is widened, no behavior changes. Debug configuration only -- a
// Release build of Privon.Windows carries no such grant.
#if DEBUG
[assembly: InternalsVisibleTo("Privon.App.Tests")]
#endif

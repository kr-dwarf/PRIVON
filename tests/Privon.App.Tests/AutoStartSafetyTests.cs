using Privon.App;

namespace Privon.App.Tests;

// PRIVON 0.4.9 -- AutoStart ownership, stale paths and temporary locations. Fake registry; paths are synthetic strings.
public class AutoStartSafetyTests
{
    private const string Here = @"C:\Apps\PRIVON-new\PRIVON.exe";
    private const string Old = @"C:\Apps\PRIVON-old\PRIVON.exe";
    private const string Temp = @"C:\Users\x\AppData\Local\Temp\";

    private static WindowsAutoStartCoordinator Coordinator(
        FakeWindowsAutoStartRegistration registration, string executable = Here, params string[] existingFiles) =>
        new(registration, () => executable, path => existingFiles.Contains(path, StringComparer.OrdinalIgnoreCase), () => Temp);

    private static FakeWindowsAutoStartRegistration Seeded(string commandLine)
    {
        var registration = new FakeWindowsAutoStartRegistration();
        registration.Seed("PRIVON", commandLine);
        return registration;
    }

    [Fact]
    public void NoValue_IsOff() => Assert.Equal(AutoStartState.Off, Coordinator(new FakeWindowsAutoStartRegistration()).GetState());

    [Theory]
    [InlineData("\"C:\\Apps\\PRIVON-new\\PRIVON.exe\"")]
    [InlineData("\"c:\\apps\\privon-new\\privon.EXE\"")]
    public void ThisExecutable_IsHere_WhateverTheCasing(string stored) => Assert.Equal(AutoStartState.Here, Coordinator(Seeded(stored)).GetState());

    [Fact]
    public void AnotherExistingCopy_IsReportedAsSuch() =>
        Assert.Equal(AutoStartState.OtherCopy, Coordinator(Seeded($"\"{Old}\""), existingFiles: Old).GetState());

    [Fact]
    public void AMissingFile_IsStale() => Assert.Equal(AutoStartState.Stale, Coordinator(Seeded($"\"{Old}\"")).GetState());

    [Theory]
    [InlineData("\"C:\\Tools\\Other.exe\"")]
    [InlineData("\"C:\\Apps\\PRIVON-old\\PRIVON.exe\" --minimized")]
    [InlineData("C:\\Apps\\PRIVON-new\\PRIVON.exe")]
    [InlineData("\"PRIVON.exe\"")]
    [InlineData("cmd /c start x")]
    [InlineData("\"\"")]
    public void AValuePrivonDidNotWrite_IsNeverOverwrittenOrDeleted(string stored)
    {
        var registration = Seeded(stored);
        var coordinator = Coordinator(registration);

        Assert.Equal(AutoStartState.Foreign, coordinator.GetState());
        Assert.False(coordinator.TryEnable());
        Assert.False(coordinator.TryDisable());
        Assert.Equal(0, registration.TrySetValueCallCount);
        Assert.Equal(0, registration.TryDeleteValueCallCount);
    }

    [Fact]
    public void AnUnreadableValue_IsForeign_AndUntouched()
    {
        var registration = new FakeWindowsAutoStartRegistration { Unreadable = true };
        var coordinator = Coordinator(registration);

        Assert.Equal(AutoStartState.Foreign, coordinator.GetState());
        Assert.False(coordinator.TryEnable());
        Assert.False(coordinator.TryDisable());
        Assert.Equal(0, registration.TrySetValueCallCount + registration.TryDeleteValueCallCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AnOldPrivonRegistration_IsMovedHereOnlyByTheUsersAction(bool oldStillExists)
    {
        var registration = Seeded($"\"{Old}\"");
        var coordinator = oldStillExists ? Coordinator(registration, existingFiles: Old) : Coordinator(registration);

        _ = coordinator.GetState();
        Assert.Equal(0, registration.TrySetValueCallCount);

        Assert.True(coordinator.TryEnable());
        Assert.Equal(AutoStartState.Here, coordinator.GetState());
    }

    [Fact]
    public void ATemporaryExecutable_IsNotRegistered_AndDoesNotReplaceAnExistingRegistration()
    {
        var registration = Seeded($"\"{Old}\"");
        var coordinator = Coordinator(registration, Temp + @"zip123\PRIVON.exe", Old);

        Assert.Equal(AutoStartState.TemporaryLocation, coordinator.GetState());
        Assert.False(coordinator.TryEnable());
        Assert.Equal(0, registration.TrySetValueCallCount);
    }

    [Theory]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\a\PRIVON.exe", true)]
    [InlineData(@"C:\USERS\X\APPDATA\LOCAL\TEMP\PRIVON.exe", true)]
    [InlineData(@"C:\Users\x\AppData\Local\Temporary\PRIVON.exe", false)]
    [InlineData(@"C:\Users\x\AppData\Local\Temp\..\Programs\PRIVON.exe", false)]
    [InlineData(@"C:\Apps\PRIVON.exe", false)]
    [InlineData(null, false)]
    public void TemporaryLocation(string? executable, bool expected) => Assert.Equal(expected, ExecutableLocation.IsTemporary(executable, Temp));
}

public class AutoStartPresentationTests
{
    [Fact]
    public void AChromeReconnectNotice_IsKeptInFrontOfTheStartupNotice()
    {
        foreach (var state in new[] { AutoStartState.OtherCopy, AutoStartState.Stale })
        {
            var combined = AutoStartPresentation.ComposeNotification(state, chromeReconnectShown: true)!;
            Assert.StartsWith(AutoStartPresentation.ChromeReconnectNotice, combined, StringComparison.Ordinal);
            Assert.EndsWith(AutoStartPresentation.Notification(state)!, combined, StringComparison.Ordinal);
            Assert.True(combined.Length <= 255, "a balloon text is cut after 255 characters");
            Assert.Equal(AutoStartPresentation.Notification(state), AutoStartPresentation.ComposeNotification(state, chromeReconnectShown: false));
        }

        Assert.Null(AutoStartPresentation.ComposeNotification(AutoStartState.Here, chromeReconnectShown: true));
    }

    [Theory]
    [InlineData((int)AutoStartState.Off, true, false)]
    [InlineData((int)AutoStartState.Here, true, false)]
    [InlineData((int)AutoStartState.OtherCopy, true, true)]
    [InlineData((int)AutoStartState.Stale, true, true)]
    [InlineData((int)AutoStartState.Foreign, false, false)]
    [InlineData((int)AutoStartState.TemporaryLocation, false, false)]
    public void EachState_HasItsWordingAndAvailability(int value, bool canToggle, bool notifies)
    {
        var state = (AutoStartState)value;
        Assert.StartsWith("Launch at Windows Startup", AutoStartPresentation.MenuText(state));
        Assert.Equal(canToggle, AutoStartPresentation.CanToggle(state));
        Assert.Equal(notifies, AutoStartPresentation.Notification(state) is not null);
    }
}

public class ChromeConnectionFromATemporaryFolderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "PrivonTempLocationTests_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConnectAndReconnect_DoNothing_AndSayWhy(bool reconnect)
    {
        var store = Privon.Storage.PrivonLocalStore.OpenOrCreate(_root);
        var environment = new FakeNativeMessagingHostRegistrationEnvironment();
        var surfaces = new List<FakeSettingsSurface>();
        using var coordinator = new SettingsCoordinator(
            new ProtectionCategorySettingsService(store),
            new UserExceptionService(store),
            Privon.Detection.DetectionPipeline.CreateDefault(),
            () => false,
            () => { var surface = new FakeSettingsSurface(); surfaces.Add(surface); return surface; },
            new NativeMessagingHostRegistrationCoordinator(environment),
            isTemporaryLocation: () => true);
        coordinator.ShowRequested();
        var before = surfaces[0].LastRenderedState!.ChromeNativeMessagingReadiness;

        if (reconnect) surfaces[0].RaiseChromeNativeMessagingRepairRequested();
        else surfaces[0].RaiseChromeNativeMessagingProvisionRequested();

        Assert.Equal(SettingsCoordinator.TemporaryLocationMessage, surfaces[0].LastRenderedState!.StatusMessage);
        Assert.Equal(before, surfaces[0].LastRenderedState!.ChromeNativeMessagingReadiness);
    }
}

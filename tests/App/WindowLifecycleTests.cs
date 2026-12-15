using QTranslateNext.App.Services;
using QTranslateNext.Core.Models;
using AvaloniaWindowState = Avalonia.Controls.WindowState;

namespace QTranslateNext.Tests.App;

public class WindowLifecycleTests
{
    private static UiSettings Settings(bool startMinimized, bool closeToTray = false)
        => Defaults.CreateAppSettings().Ui with
        {
            StartMinimized = startMinimized,
            CloseToTray = closeToTray
        };

    [Fact]
    public void StartMinimized_DoesNotAssignMainWindowOrShow_AndUsesExplicitShutdown()
    {
        var log = new List<string>();
        var policy = new AppLifecyclePolicy(log.Add);
        var plan = StartupWindowPlan.For(Settings(startMinimized: true));
        var assignments = 0;
        var shows = 0;

        policy.ApplyStartup(plan, () => assignments++, () => shows++);

        Assert.Equal(StartupWindowMode.MinimizedToTray, plan.Mode);
        Assert.False(plan.AssignMainWindow);
        Assert.False(plan.ShowWindow);
        Assert.True(plan.UseExplicitShutdown);
        Assert.Equal(0, assignments);
        Assert.Equal(0, shows);
        Assert.Equal(["startup mode=minimized-to-tray"], log);
    }

    [Fact]
    public void NormalStart_AssignsMainWindowWithoutExplicitShow_AndUsesExplicitShutdown()
    {
        var log = new List<string>();
        var policy = new AppLifecyclePolicy(log.Add);
        var plan = StartupWindowPlan.For(Settings(startMinimized: false));
        var assignments = 0;
        var shows = 0;

        policy.ApplyStartup(plan, () => assignments++, () => shows++);

        Assert.Equal(StartupWindowMode.Normal, plan.Mode);
        Assert.True(plan.AssignMainWindow);
        Assert.False(plan.ShowWindow);
        Assert.True(plan.UseExplicitShutdown);
        Assert.Equal(1, assignments);
        Assert.Equal(0, shows);
        Assert.Equal(["startup mode=normal"], log);
    }

    [Fact]
    public void ClosingWithCloseToTrayFalse_InvokesShutdown()
    {
        var policy = new AppLifecyclePolicy(_ => { });
        var shutdowns = 0;
        var hides = 0;

        var cancel = policy.HandleWindowClosing(
            Settings(startMinimized: false, closeToTray: false),
            () => shutdowns++,
            () => hides++);

        Assert.False(cancel);
        Assert.Equal(1, shutdowns);
        Assert.Equal(0, hides);
    }

    [Fact]
    public void ClosingWithCloseToTrayTrue_CancelsAndHidesWithoutShutdown()
    {
        var policy = new AppLifecyclePolicy(_ => { });
        var shutdowns = 0;
        var hides = 0;

        var cancel = policy.HandleWindowClosing(
            Settings(startMinimized: false, closeToTray: true),
            () => shutdowns++,
            () => hides++);

        Assert.True(cancel);
        Assert.Equal(0, shutdowns);
        Assert.Equal(1, hides);
    }

    [Fact]
    public void HiddenStart_DoesNotImposeSavedMaximizedStateOnFirstShow()
    {
        Assert.Equal(
            AvaloniaWindowState.Normal,
            WindowStateGuard.StateForShow(AvaloniaWindowState.Maximized, maximizedThisSession: false));
        Assert.Equal(
            AvaloniaWindowState.Maximized,
            WindowStateGuard.StateForShow(AvaloniaWindowState.Maximized, maximizedThisSession: true));
    }

    [Theory]
    [InlineData(false, AvaloniaWindowState.Normal, false)]
    [InlineData(false, AvaloniaWindowState.Maximized, false)]
    [InlineData(true, AvaloniaWindowState.Minimized, false)]
    [InlineData(true, AvaloniaWindowState.Normal, true)]
    [InlineData(true, AvaloniaWindowState.Maximized, true)]
    public void GeometryIsSavedOnlyWhenVisibleAndNotMinimized(
        bool isVisible,
        AvaloniaWindowState state,
        bool expected)
        => Assert.Equal(expected, WindowStateGuard.CanSave(isVisible, state));
}

using QTranslateNext.App.Services;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Tests.App;

public class WindowPlacementCalculatorTests
{
    private static readonly ScreenRect Area = new(100, 50, 1920, 1000);

    [Fact]
    public void NearCursor_UsesSmallOffsetInsideWorkingArea()
    {
        var point = WindowPlacementCalculator.Calculate(
            WindowPlacement.NearCursor, Area, 480, 320, new ScreenPoint(500, 400));

        Assert.Equal(new ScreenPoint(516, 416), point);
    }

    [Fact]
    public void NearCursor_ClampsToWorkingArea()
    {
        var point = WindowPlacementCalculator.Calculate(
            WindowPlacement.NearCursor, Area, 480, 320, new ScreenPoint(5000, 5000));

        Assert.Equal(new ScreenPoint(Area.Right - 480, Area.Bottom - 320), point);
    }

    [Fact]
    public void LastPosition_KeepsSavedPositionWhenItFits()
    {
        var saved = new ScreenPoint(700, 300);

        var point = WindowPlacementCalculator.Calculate(
            WindowPlacement.LastPosition, Area, 480, 320, new ScreenPoint(500, 400), saved);

        Assert.Equal(saved, point);
    }

    [Fact]
    public void LastPosition_CentersWhenSavedPositionIsOutsideWorkingArea()
    {
        var point = WindowPlacementCalculator.Calculate(
            WindowPlacement.LastPosition, Area, 480, 320, new ScreenPoint(500, 400),
            new ScreenPoint(-900, -900));

        Assert.Equal(new ScreenPoint(820, 390), point);
    }

    [Fact]
    public void Center_UsesWorkingAreaOfActiveScreen()
    {
        var point = WindowPlacementCalculator.Calculate(
            WindowPlacement.Center, Area, 480, 320, new ScreenPoint(500, 400));

        Assert.Equal(new ScreenPoint(820, 390), point);
    }
}

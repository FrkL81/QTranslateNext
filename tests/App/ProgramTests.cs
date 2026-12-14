using System.Reflection;
using System.Runtime.CompilerServices;
using AvaloniaApp = QTranslateNext.App.App;

namespace QTranslateNext.Tests.App;

public sealed class ProgramTests
{
    [Fact]
    public void Main_IsSynchronousStaAndReturnsInt()
    {
        var program = typeof(AvaloniaApp).Assembly.GetType(
            "QTranslateNext.App.Program", throwOnError: true)!;

        var main = program.GetMethod(
            "Main", BindingFlags.Public | BindingFlags.Static)!;

        Assert.NotNull(main);
        Assert.Equal(typeof(int), main.ReturnType);
        Assert.False(main.IsDefined(typeof(AsyncStateMachineAttribute), inherit: false));
        Assert.True(main.IsDefined(typeof(STAThreadAttribute), inherit: false));

        var parameters = main.GetParameters();
        Assert.Single(parameters);
        Assert.Equal(typeof(string[]), parameters[0].ParameterType);
    }
}

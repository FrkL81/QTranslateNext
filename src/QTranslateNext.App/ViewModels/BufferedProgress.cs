using Avalonia.Threading;

namespace QTranslateNext.App.ViewModels;

/// <summary>
/// Agrupa las actualizaciones de texto ~50 ms para no redibujar la UI con cada fragmento.
/// </summary>
internal sealed class BufferedProgress : IProgress<string>
{
    private readonly Action<string> _report;
    private readonly TimeSpan _interval = TimeSpan.FromMilliseconds(50);
    private readonly object _sync = new();
    private string _latest = string.Empty;
    private bool _scheduled;

    public BufferedProgress(Action<string> report) => _report = report;

    public void Report(string value)
    {
        lock (_sync)
        {
            _latest = value;
            if (_scheduled)
            {
                return;
            }

            _scheduled = true;
        }

        _ = Task.Run(async () =>
        {
            await Task.Delay(_interval);
            FlushCore();
        });
    }

    /// <summary>Vuelca el texto final antes de actualizar el estado.</summary>
    public void Flush(string? final = null)
    {
        if (final is not null)
        {
            lock (_sync)
            {
                _latest = final;
            }
        }

        FlushCore();
    }

    private void FlushCore()
    {
        string value;
        lock (_sync)
        {
            _scheduled = false;
            value = _latest;
        }

        Dispatcher.UIThread.Post(() => _report(value));
    }
}

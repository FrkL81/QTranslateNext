using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>Carga, expone y guarda settings.json. Los secretos no pasan por aquí.</summary>
public interface ISettingsService
{
    AppSettings Current { get; }

    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);

    event EventHandler<AppSettings> Changed;
}

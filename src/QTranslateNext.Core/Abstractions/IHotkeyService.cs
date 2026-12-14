using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Abstractions;

/// <summary>
/// Registra atajos globales (RegisterHotKey) y detecta la doble copia pasivamente.
/// Debe informar si un atajo no pudo registrarse por estar ocupado.
/// </summary>
public interface IHotkeyService
{
    bool Start(HotkeySettings settings);

    void Stop();

    void SetPaused(bool paused);

    IReadOnlyList<string> RegistrationErrors { get; }

    event EventHandler<TriggerKind> Triggered;
}

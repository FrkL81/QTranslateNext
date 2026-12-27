using System.Text;
using QTranslateNext.Core.Abstractions;
using QTranslateNext.Core.Models;

namespace QTranslateNext.Core.Services;

/// <summary>
/// Coordina la traducción completa: idiomas → términos → prompt → caché → proveedor
/// en streaming → almacenamiento. Aplica reintento único, tiempo de inactividad,
/// cancelación y traducción por partes ante errores de longitud (spec §15.2).
/// </summary>
public sealed class TranslationOrchestrator : ITranslationOrchestrator
{
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(5);

    private readonly IProviderRegistry _providers;
    private readonly ILanguageResolver _languages;
    private readonly ITerminologyService _terms;
    private readonly IPromptBuilder _prompts;
    private readonly ITranslationCache _cache;
    private readonly ISettingsService _settings;
    private readonly IProfileRepository _profiles;
    private readonly ILanguageFallbackDetector? _fallbackDetector;

    public TranslationOrchestrator(
        IProviderRegistry providers,
        ITranslationCache cache,
        ILanguageResolver languages,
        ITerminologyService terms,
        IPromptBuilder prompts,
        IHistoryRepository history,
        ISettingsService settings,
        IProfileRepository profiles,
        ILanguageFallbackDetector? fallbackDetector = null)
    {
        _providers = providers;
        _cache = cache;
        _languages = languages;
        _terms = terms;
        _prompts = prompts;
        // IHistoryRepository se mantiene en el contrato del constructor; la tabla única
        // se escribe a través de ITranslationCache, que también expone el historial.
        _ = history;
        _settings = settings;
        _profiles = profiles;
        _fallbackDetector = fallbackDetector;
    }

    public async Task<TranslationResult> TranslateAsync(
        TranslationRequest request,
        IProgress<string>? partial = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Sale del hilo de UI antes de cualquier trabajo (Task.Yield captura el SynchronizationContext).
        await Task.Delay(1, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var settings = _settings.Current;
        var languages = _languages.Resolve(request.Text, request.SourceLanguage, request.TargetLanguage);

        if (IsAuto(request.SourceLanguage) &&
            string.Equals(languages.Source, "unknown", StringComparison.OrdinalIgnoreCase) &&
            settings.Languages.UseLlmDetectionFallback &&
            _fallbackDetector is not null)
        {
            string? detected = null;
            try
            {
                detected = await _fallbackDetector.DetectLanguageCodeAsync(request.Text, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                // La cancelación del usuario siempre se propaga.
                throw;
            }
            catch (Exception)
            {
                // Un fallback fallido nunca aborta la traducción principal.
                detected = null;
            }

            if (!string.IsNullOrWhiteSpace(detected) && LanguageSettings.IsValidCode(detected))
            {
                // Recalcula el par con la regla Primary/Secondary: si el modelo detecta
                // el idioma principal, el destino pasa al secundario (evita es → es).
                languages = _languages.Resolve(request.Text, detected, request.TargetLanguage);
            }
        }

        await _terms.ReloadAsync(cancellationToken);
        var terms = _terms.FindMatches(request.Text, languages.Source, languages.Target);

        var profiles = await _profiles.LoadAllAsync(cancellationToken);
        var profile = profiles.FirstOrDefault(p =>
            string.Equals(p.Name, request.ProfileName, StringComparison.OrdinalIgnoreCase))
            ?? profiles.FirstOrDefault()
            ?? Defaults.CreateProfiles()[0];

        var prompt = _prompts.Build(request.Text, languages, profile, terms);
        var provider = _providers.Get(settings.Provider.Name);
        var cacheKey = CacheKeys.Compute(
            request.Text,
            languages.Source,
            languages.Target,
            provider.Name,
            settings.Provider.Model,
            prompt.SystemPrompt);

        if (settings.Storage.SaveTranslations)
        {
            var cached = await _cache.TryGetAsync(cacheKey, cancellationToken);
            if (cached is not null)
            {
                partial?.Report(cached.TranslatedText);
                return cached with { FromCache = true };
            }
        }

        string translated;
        var usedProvider = provider;

        try
        {
            translated = await ExecuteWithPolicyAsync(
                provider, prompt, settings, partial, cancellationToken);
        }
        catch (TranslationException ex) when (ex.Kind == TranslationErrorKind.ContextLength)
        {
            // Salvaguarda: no es un límite impuesto por la aplicación.
            translated = await TranslateInPartsAsync(
                request.Text, languages, profile, provider, settings, partial, cancellationToken);
        }
        catch (TranslationException ex) when (IsRetryable(ex.Kind) && HasFallback(settings, provider))
        {
            usedProvider = _providers.Get(settings.Errors.FallbackProvider!);
            partial?.Report(string.Empty);
            translated = await ExecuteWithPolicyAsync(
                usedProvider, prompt, settings, partial, cancellationToken);
        }

        var result = new TranslationResult(
            translated,
            request.Text,
            languages.Source,
            languages.Target,
            profile.Name,
            usedProvider.Name,
            settings.Provider.Model,
            cacheKey,
            DateTime.UtcNow,
            false);

        if (settings.Storage.SaveTranslations)
        {
            await _cache.StoreAsync(result, cancellationToken);
            await _cache.PurgeAsync(settings.Storage.MaxEntries, cancellationToken);
        }

        return result;
    }

    private async Task<string> ExecuteWithPolicyAsync(
        ITranslationProvider provider,
        TranslationPrompt prompt,
        AppSettings settings,
        IProgress<string>? partial,
        CancellationToken cancellationToken)
    {
        try
        {
            return await StreamAsync(provider, prompt, settings, partial, cancellationToken);
        }
        catch (TranslationException ex)
            when (IsRetryable(ex.Kind) && settings.Errors.RetryOnce)
        {
            partial?.Report(string.Empty);

            if (ex.RetryAfter is { } retryAfter)
            {
                var delay = retryAfter > MaxRetryAfter ? MaxRetryAfter : retryAfter;
                await Task.Delay(delay, cancellationToken);
            }

            return await StreamAsync(provider, prompt, settings, partial, cancellationToken);
        }
    }

    /// <summary>
    /// Streaming con tiempo de INACTIVIDAD (no de duración total): un texto largo nunca
    /// falla solo por tardar, siempre que sigan llegando fragmentos.
    /// </summary>
    private static async Task<string> StreamAsync(
        ITranslationProvider provider,
        TranslationPrompt prompt,
        AppSettings settings,
        IProgress<string>? partial,
        CancellationToken cancellationToken)
    {
        using var inactivity = new CancellationTokenSource();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, inactivity.Token);

        var timeout = TimeSpan.FromSeconds(Math.Max(1, settings.Errors.InactivityTimeoutSeconds));
        var lastChunk = DateTime.UtcNow;

        var watchdog = Task.Run(async () =>
        {
            try
            {
                while (!linked.IsCancellationRequested)
                {
                    await Task.Delay(250, linked.Token);
                    if (DateTime.UtcNow - lastChunk >= timeout)
                    {
                        await inactivity.CancelAsync();
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // El streaming terminó o el usuario canceló.
            }
        });

        var accumulated = new StringBuilder();

        try
        {
            await foreach (var chunk in provider
                .StreamTranslationAsync(prompt, settings.Provider.Model, linked.Token)
                .WithCancellation(linked.Token))
            {
                lastChunk = DateTime.UtcNow;
                accumulated.Append(chunk);
                partial?.Report(accumulated.ToString());
            }
        }
        catch (TranslationException ex) when (ex.Kind == TranslationErrorKind.Cancelled)
        {
            if (inactivity.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                throw new TranslationException(
                    TranslationErrorKind.Timeout,
                    $"El proveedor no envió fragmentos durante {timeout.TotalSeconds:0} segundos.");
            }

            // El proveedor informa de Cancelled; la API del orquestador usa la cancelación estándar.
            throw new OperationCanceledException(ex.Message, ex, cancellationToken);
        }
        catch (OperationCanceledException)
            when (inactivity.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            throw new TranslationException(
                TranslationErrorKind.Timeout,
                $"El proveedor no envió fragmentos durante {timeout.TotalSeconds:0} segundos.");
        }
        finally
        {
            await inactivity.CancelAsync();
            await watchdog;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return accumulated.ToString();
    }

    private async Task<string> TranslateInPartsAsync(
        string text,
        LanguagePair languages,
        TranslationProfile profile,
        ITranslationProvider provider,
        AppSettings settings,
        IProgress<string>? partial,
        CancellationToken cancellationToken)
    {
        var chunks = SplitIntoChunks(text, Math.Max(500, settings.Errors.ChunkFallbackChars));
        var separator = text.Contains("\r\n\r\n", StringComparison.Ordinal) ? "\r\n\r\n" : "\n\n";
        var result = new StringBuilder();

        partial?.Report(string.Empty);

        foreach (var chunk in chunks)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var chunkTerms = _terms.FindMatches(chunk, languages.Source, languages.Target);
            var chunkPrompt = _prompts.Build(chunk, languages, profile, chunkTerms);
            var part = await ExecuteWithPolicyAsync(
                provider, chunkPrompt, settings, null, cancellationToken);

            if (result.Length > 0)
            {
                result.Append(separator);
            }

            result.Append(part);
            partial?.Report(result.ToString());
        }

        return result.ToString();
    }

    /// <summary>Divide por párrafos y, si un párrafo es demasiado largo, por palabras.</summary>
    private static IReadOnlyList<string> SplitIntoChunks(string text, int maxChars)
    {
        var normalized = text.Replace("\r\n", "\n", StringComparison.Ordinal);
        var chunks = new List<string>();

        foreach (var paragraph in normalized.Split("\n\n", StringSplitOptions.None))
        {
            if (paragraph.Length <= maxChars)
            {
                chunks.Add(paragraph);
                continue;
            }

            var current = new StringBuilder();
            foreach (var word in paragraph.Split(' '))
            {
                if (current.Length > 0 && current.Length + 1 + word.Length > maxChars)
                {
                    chunks.Add(current.ToString());
                    current.Clear();
                }

                if (current.Length > 0)
                {
                    current.Append(' ');
                }

                current.Append(word);
            }

            if (current.Length > 0)
            {
                chunks.Add(current.ToString());
            }
        }

        return chunks.Count > 0 ? chunks : [string.Empty];
    }

    private static bool IsAuto(string? value)
        => string.IsNullOrWhiteSpace(value) ||
           string.Equals(value.Trim(), "auto", StringComparison.OrdinalIgnoreCase);

    private static bool IsRetryable(TranslationErrorKind kind) => kind is
        TranslationErrorKind.Network or TranslationErrorKind.Timeout or TranslationErrorKind.RateLimit;

    private static bool HasFallback(AppSettings settings, ITranslationProvider current)
        => !string.IsNullOrWhiteSpace(settings.Errors.FallbackProvider) &&
           !string.Equals(settings.Errors.FallbackProvider, current.Name, StringComparison.OrdinalIgnoreCase);
}

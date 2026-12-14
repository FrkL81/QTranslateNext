namespace QTranslateNext.Infrastructure.Platform;

/// <summary>
/// Contadores de la primera y segunda pulsación de Ctrl+C. Se comparten entre el
/// hilo de atajos y la captura sin cambiar el contrato público del event Triggered.
/// </summary>
public sealed class DoubleCopyState
{
    private long _firstCounter;
    private long _triggerCounter;
    private int _hasFirst;
    private int _hasTrigger;

    public bool HasFirst => Volatile.Read(ref _hasFirst) == 1;

    public long FirstCounter => Interlocked.Read(ref _firstCounter);

    public long TriggerCounter => Interlocked.Read(ref _triggerCounter);

    public void MarkFirst(long counter)
    {
        Interlocked.Exchange(ref _firstCounter, counter);
        Volatile.Write(ref _hasFirst, 1);
    }

    public void MarkTrigger(long firstCounter, long triggerCounter)
    {
        Interlocked.Exchange(ref _firstCounter, firstCounter);
        Interlocked.Exchange(ref _triggerCounter, triggerCounter);
        Volatile.Write(ref _hasFirst, 1);
        Volatile.Write(ref _hasTrigger, 1);
    }

    public bool TryGetTrigger(out long firstCounter, out long triggerCounter)
    {
        var hasTrigger = Volatile.Read(ref _hasTrigger) == 1;
        firstCounter = FirstCounter;
        triggerCounter = TriggerCounter;
        return hasTrigger;
    }

    public void ClearTrigger()
        => Volatile.Write(ref _hasTrigger, 0);
}

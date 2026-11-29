using System.Collections.Concurrent;

namespace GameTrack.Api.Auth;

/// <summary>
/// Скользящее окно в памяти процесса: для каждого ключа хранятся отметки
/// времени событий за последние <c>window</c>. Состояние сбрасывается
/// перезапуском — для лабораторной этого достаточно (как в эталоне PR #6).
/// </summary>
public sealed class SlidingWindowCounter
{
    /// <summary>Потолок числа ключей — защита памяти от перебора логинов/IP.</summary>
    private const int MaxKeys = 10_000;

    private readonly ConcurrentDictionary<string, Queue<DateTimeOffset>> _events = new(StringComparer.Ordinal);
    private readonly TimeProvider _timeProvider;
    private readonly TimeSpan _window;

    public SlidingWindowCounter(TimeProvider timeProvider, TimeSpan window)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        _timeProvider = timeProvider;
        _window = window;
    }

    /// <summary>Сколько событий по ключу попало в текущее окно.</summary>
    public int Count(string key)
    {
        if (!_events.TryGetValue(key, out var queue))
        {
            return 0;
        }

        lock (queue)
        {
            Trim(queue);
            return queue.Count;
        }
    }

    /// <summary>Добавляет событие по ключу.</summary>
    public void Add(string key)
    {
        if (_events.Count >= MaxKeys)
        {
            Cleanup();
        }

        var queue = _events.GetOrAdd(key, static _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            Trim(queue);
            queue.Enqueue(_timeProvider.GetUtcNow());
        }
    }

    /// <summary>Атомарно: если событий меньше лимита — учесть новое и вернуть true.</summary>
    public bool TryAdd(string key, int limit)
    {
        if (_events.Count >= MaxKeys)
        {
            Cleanup();
        }

        var queue = _events.GetOrAdd(key, static _ => new Queue<DateTimeOffset>());
        lock (queue)
        {
            Trim(queue);
            if (queue.Count >= limit)
            {
                return false;
            }

            queue.Enqueue(_timeProvider.GetUtcNow());
            return true;
        }
    }

    private void Trim(Queue<DateTimeOffset> queue)
    {
        var border = _timeProvider.GetUtcNow() - _window;
        while (queue.Count > 0 && queue.Peek() <= border)
        {
            queue.Dequeue();
        }
    }

    private void Cleanup()
    {
        foreach (var (key, queue) in _events)
        {
            lock (queue)
            {
                Trim(queue);
                if (queue.Count == 0)
                {
                    _events.TryRemove(key, out _);
                }
            }
        }
    }
}

/// <summary>
/// Лимит регистраций: не больше 5 попыток в час с одного IP. Считаются все
/// попытки, проверка выполняется до разбора тела (как в эталоне).
/// </summary>
public sealed class RegisterLimiter
{
    public const int Limit = 5;

    public static readonly TimeSpan Window = TimeSpan.FromHours(1);

    private readonly SlidingWindowCounter _counter;

    public RegisterLimiter(TimeProvider timeProvider)
    {
        _counter = new SlidingWindowCounter(timeProvider, Window);
    }

    public bool TryAcquire(string clientIp) => _counter.TryAdd(clientIp, Limit);
}

/// <summary>
/// Лимит неудачных входов: после 5 неудач за 15 минут по паре «логин + IP»
/// следующий отказ отвечает 429. Успешный вход лимитер не трогает.
/// </summary>
public sealed class LoginFailureLimiter
{
    public const int Limit = 5;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(15);

    private readonly SlidingWindowCounter _counter;

    public LoginFailureLimiter(TimeProvider timeProvider)
    {
        _counter = new SlidingWindowCounter(timeProvider, Window);
    }

    public bool ShouldBlock(string? login, string clientIp) => _counter.Count(Key(login, clientIp)) >= Limit;

    public void RegisterFailure(string? login, string clientIp) => _counter.Add(Key(login, clientIp));

    private static string Key(string? login, string clientIp)
    {
        var normalized = (login ?? string.Empty).Trim().ToLowerInvariant();
        if (normalized.Length > 50)
        {
            normalized = normalized[..50];
        }

        return $"{normalized}|{clientIp}";
    }
}

/// <summary>IP клиента — только адрес соединения (заголовкам X-Forwarded-For не доверяем).</summary>
public static class ClientIp
{
    public static string Of(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
    }
}

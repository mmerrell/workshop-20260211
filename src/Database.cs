using System.Collections.Concurrent;

namespace PharmacyWorkflow;

/// <summary>
/// Simple in-memory database for demo purposes.
/// </summary>
public static class Database
{
    private static readonly ConcurrentDictionary<string, bool> _locks = new();
    private static readonly ConcurrentDictionary<string, string> _orderStatus = new();
    private static readonly ConcurrentDictionary<string, bool> _approvals = new();

    public static bool TryLock(string orderId)
    {
        return _locks.TryAdd(orderId, true);
    }

    public static void Unlock(string orderId)
    {
        _locks.TryRemove(orderId, out _);
    }

    public static bool IsLocked(string orderId)
    {
        return _locks.ContainsKey(orderId);
    }

    public static void SetStatus(string orderId, string status)
    {
        _orderStatus[orderId] = status;
    }

    public static string? GetStatus(string orderId)
    {
        return _orderStatus.TryGetValue(orderId, out var status) ? status : null;
    }

    public static void SetApproval(string orderId, bool approved)
    {
        _approvals[orderId] = approved;
    }

    public static bool? GetApproval(string orderId)
    {
        return _approvals.TryGetValue(orderId, out var approved) ? approved : null;
    }

    public static void Reset()
    {
        _locks.Clear();
        _orderStatus.Clear();
        _approvals.Clear();
    }

    public static void ShowState()
    {
        Console.WriteLine("\n=== Database State ===");
        Console.WriteLine($"Locked orders: {string.Join(", ", _locks.Keys)}");
        foreach (var (id, status) in _orderStatus)
            Console.WriteLine($"  {id}: {status}");
        Console.WriteLine();
    }
}

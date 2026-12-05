using System.Collections.Concurrent;

namespace ChurchReader.Server.Hubs;

public sealed class ReaderConnectionTracker
{
    private readonly ConcurrentDictionary<string, byte> _readerConnections = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte> _adminConnections = new(StringComparer.Ordinal);

    public int ReaderCount => _readerConnections.Count;
    public int AdminCount => _adminConnections.Count;

    public bool AddReader(string connectionId) => _readerConnections.TryAdd(connectionId, 0);
    public bool AddAdmin(string connectionId) => _adminConnections.TryAdd(connectionId, 0);

    public bool Remove(string connectionId)
    {
        var removedReader = _readerConnections.TryRemove(connectionId, out _);
        _adminConnections.TryRemove(connectionId, out _);
        return removedReader;
    }
}

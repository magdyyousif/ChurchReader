using ChurchReader.Server.Data;
using ChurchReader.Server.Data.Models;

namespace ChurchReader.Server.Auth;

public sealed record ControlTransferEvent(
    string? PreviousControllerId,
    string? PreviousControllerName,
    string? NewControllerId,
    string? NewControllerName,
    int Revision);

public sealed class ControllerLockService(LiveStateRepository liveStateRepository)
{
    public event Func<ControlTransferEvent, Task>? OnControlTransferred;

    public async Task<LiveStateRecord> ClaimIfUnoccupiedAsync(
        string controllerId,
        string controllerName,
        CancellationToken ct = default)
    {
        var current = await liveStateRepository.GetAsync(ct);
        if (!string.IsNullOrEmpty(current.ActiveControllerId) &&
            !string.Equals(current.ActiveControllerId, controllerId, StringComparison.Ordinal))
        {
            return current;
        }

        var updated = await liveStateRepository.UpdateAsync(s => s with
        {
            ActiveControllerId = controllerId,
            ActiveControllerName = controllerName
        }, ct);

        await NotifyTransferAsync(current.ActiveControllerId, current.ActiveControllerName, controllerId, controllerName, updated.Revision);
        return updated;
    }

    public async Task<LiveStateRecord> TakeOverControlAsync(
        string controllerId,
        string controllerName,
        CancellationToken ct = default)
    {
        var previous = await liveStateRepository.GetAsync(ct);
        var updated = await liveStateRepository.UpdateAsync(s => s with
        {
            ActiveControllerId = controllerId,
            ActiveControllerName = controllerName
        }, ct);

        await NotifyTransferAsync(previous.ActiveControllerId, previous.ActiveControllerName, controllerId, controllerName, updated.Revision);
        return updated;
    }

    public async Task<LiveStateRecord> ReleaseControlAsync(string controllerId, CancellationToken ct = default)
    {
        var current = await liveStateRepository.GetAsync(ct);
        if (!string.Equals(current.ActiveControllerId, controllerId, StringComparison.Ordinal))
        {
            return current;
        }

        var updated = await liveStateRepository.UpdateAsync(s => s with
        {
            ActiveControllerId = null,
            ActiveControllerName = null
        }, ct);

        await NotifyTransferAsync(current.ActiveControllerId, current.ActiveControllerName, null, null, updated.Revision);
        return updated;
    }

    public async Task<(bool IsActive, LiveStateRecord State)> CheckActiveControllerAsync(
        string? controllerId,
        CancellationToken ct = default)
    {
        var state = await liveStateRepository.GetAsync(ct);
        var isActive = !string.IsNullOrEmpty(controllerId) &&
                       string.Equals(state.ActiveControllerId, controllerId, StringComparison.Ordinal);
        return (isActive, state);
    }

    private async Task NotifyTransferAsync(
        string? prevId,
        string? prevName,
        string? newId,
        string? newName,
        int revision)
    {
        var handler = OnControlTransferred;
        if (handler is not null)
        {
            await handler.Invoke(new ControlTransferEvent(prevId, prevName, newId, newName, revision));
        }
    }
}

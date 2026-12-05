using Microsoft.AspNetCore.SignalR;

namespace ChurchReader.Server.Hubs;

public sealed class ReaderHub(
    LiveBroadcastService broadcastService,
    ReaderConnectionTracker tracker) : Hub
{
    public const string ReadersGroup = "Readers";
    public const string AdminsGroup = "Admins";

    public override async Task OnConnectedAsync()
    {
        var role = Context.GetHttpContext()?.Request.Query["role"].ToString();
        var isAdmin = string.Equals(role, "admin", StringComparison.OrdinalIgnoreCase);

        if (isAdmin)
        {
            tracker.AddAdmin(Context.ConnectionId);
            await Groups.AddToGroupAsync(Context.ConnectionId, AdminsGroup);
        }
        else
        {
            tracker.AddReader(Context.ConnectionId);
            await Groups.AddToGroupAsync(Context.ConnectionId, ReadersGroup);
            await Clients.Group(AdminsGroup).SendAsync(
                LiveBroadcastService.ReaderCountUpdatedEvent,
                tracker.ReaderCount);
        }

        // Immediately hydrate connecting/reconnecting client with latest resolved state
        var snapshot = await broadcastService.BuildSnapshotAsync();
        await Clients.Caller.SendAsync(LiveBroadcastService.LiveStateUpdatedEvent, snapshot);

        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var wasReader = tracker.Remove(Context.ConnectionId);
        if (wasReader)
        {
            await Clients.Group(AdminsGroup).SendAsync(
                LiveBroadcastService.ReaderCountUpdatedEvent,
                tracker.ReaderCount);
        }

        await base.OnDisconnectedAsync(exception);
    }
}

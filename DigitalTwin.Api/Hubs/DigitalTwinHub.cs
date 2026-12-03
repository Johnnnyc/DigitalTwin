using Microsoft.AspNetCore.SignalR;

namespace DigitalTwin.Api.Hubs;

public class DigitalTwinHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        await Clients.Caller.SendAsync("Connected", Context.ConnectionId);
        await base.OnConnectedAsync();
    }
}
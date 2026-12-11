using Microsoft.AspNetCore.SignalR;

namespace DMS.Hubs
{
    /// <summary>
    /// Real-time "check notification" pop-ups. Only the server sends: the controllers and jobs call
    /// IHubContext&lt;NotificationsHub&gt;.Clients.Group(username).
    /// 2026-12-01 (go-live check): the browser used to choose its own group (AddToGroup) and could send
    /// to any group (SendMessageToGroup), without logging in - anyone could listen to or post into
    /// another user's pop-ups. A connection now joins only the group of its own login session, and
    /// one without a session is closed.
    /// </summary>
    public class NotificationsHub : Hub
    {
        public override async Task OnConnectedAsync()
        {
            string username = Context.GetHttpContext()?.Session.GetString("USERNAME");
            if (string.IsNullOrWhiteSpace(username))
            {
                Context.Abort();
                return;
            }
            await Groups.AddToGroupAsync(Context.ConnectionId, username);
            await base.OnConnectedAsync();
        }
    }
}

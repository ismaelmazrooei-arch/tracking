using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Hubs;

[Authorize(Policy = Permissions.NotificationsView)]
public sealed class NotificationHub : Hub;

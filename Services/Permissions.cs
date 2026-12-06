namespace VisitorTracking.Api.Services;

public static class Permissions
{
    public const string CustomersView = "Customers.View";
    public const string CustomersCreate = "Customers.Create";
    public const string CustomersUpdate = "Customers.Update";
    public const string CustomersDelete = "Customers.Delete";
    public const string CustomersAssign = "Customers.Assign";
    public const string ZonesView = "Zones.View";
    public const string ZonesCreate = "Zones.Create";
    public const string ZonesUpdate = "Zones.Update";
    public const string ZonesDelete = "Zones.Delete";
    public const string ZonesAssign = "Zones.Assign";
    public const string VisitorsView = "Visitors.View";
    public const string VisitorsManage = "Visitors.Manage";
    public const string TeamsView = "Teams.View";
    public const string TeamsManage = "Teams.Manage";
    public const string TrackingView = "Tracking.View";
    public const string TrackingSubmit = "Tracking.Submit";
    public const string TrackingHistory = "Tracking.ViewHistory";
    public const string ShiftsView = "Shifts.View";
    public const string ShiftsSelf = "Shifts.Self";
    public const string ShiftsManage = "Shifts.Manage";
    public const string VisitsView = "Visits.View";
    public const string VisitsManage = "Visits.Manage";
    public const string VisitsPerform = "Visits.Perform";
    public const string NotificationsView = "Notifications.View";
    public const string NotificationsSend = "Notifications.Send";
    public const string ReportsView = "Reports.View";
    public const string UsersManage = "Users.Manage";
    public const string RolesManage = "Roles.Manage";
    public const string PermissionsManage = "Permissions.Manage";
    public const string SettingsManage = "Settings.Manage";

    public static readonly string[] Roles = ["SuperAdmin", "Admin", "SalesManager", "Supervisor", "Visitor", "Viewer"];
    public static readonly string[] Operational =
        [CustomersView, CustomersCreate, CustomersUpdate, CustomersDelete, CustomersAssign,
            ZonesView, ZonesCreate, ZonesUpdate, ZonesDelete, ZonesAssign,
            VisitorsView, VisitorsManage, TeamsView, TeamsManage, TrackingView, TrackingSubmit,
            TrackingHistory, ShiftsView, ShiftsSelf, ShiftsManage, VisitsView, VisitsManage, VisitsPerform,
            NotificationsView, NotificationsSend, ReportsView];
    public static readonly string[] All = [.. Operational, UsersManage, RolesManage, PermissionsManage, SettingsManage];

    public static bool IsAdministrator(string role) => role is "Admin" or "SuperAdmin";

    public static bool IsAllowedByDefault(string role, string permission) => role switch
    {
        "SuperAdmin" or "Admin" => permission is not (TrackingSubmit or ShiftsSelf or VisitsPerform) && All.Contains(permission),
        "SalesManager" => permission is CustomersView or CustomersCreate or TrackingView or
            VisitorsView or VisitorsManage or TeamsView or TeamsManage or ZonesView or ZonesAssign or CustomersAssign or TrackingHistory or ShiftsView or ShiftsManage or VisitsView or VisitsManage or NotificationsView or NotificationsSend or ReportsView,
        "Supervisor" => permission is CustomersView or CustomersCreate or TrackingView or
            VisitorsView or TeamsView or ZonesView or CustomersAssign or TrackingHistory or ShiftsView or ShiftsManage or VisitsView or VisitsManage or NotificationsView or NotificationsSend or ReportsView,
        "Visitor" => permission is TrackingSubmit or ShiftsSelf or ShiftsView or TrackingHistory or VisitsView or VisitsPerform or NotificationsView,
        "Viewer" => permission is CustomersView or NotificationsView,
        _ => false
    };
}

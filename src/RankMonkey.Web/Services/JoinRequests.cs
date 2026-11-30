using RankMonkey.Web.Data;

namespace RankMonkey.Web.Services;

public static class JoinRequests
{
    public static IQueryable<JoinRequest> ForVisitor(AppDb db, int groupId, Visitor visitor)
    {
        var device = visitor.DeviceId;
        var user = visitor.UserId;
        return db.JoinRequests.Where(r => r.GroupId == groupId &&
            ((user != null && r.UserId == user) ||
             (r.DeviceId == device && (r.UserId == null || r.UserId == user))));
    }
}

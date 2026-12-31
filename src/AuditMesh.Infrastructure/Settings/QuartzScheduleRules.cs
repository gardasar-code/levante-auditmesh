using Levante.AuditMesh.Application.Settings;
using Quartz;

namespace Levante.AuditMesh.Infrastructure.Settings;

public sealed class QuartzScheduleRules : IScheduleRules
{
    public bool IsValidCron(string cron)
    {
        try
        {
            _ = new CronExpression(cron);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    public IReadOnlyList<DateTimeOffset> ListNext(string cron, string timeZone, DateTimeOffset after, int count)
    {
        var expression = new CronExpression(cron, TimeZoneInfo.FindSystemTimeZoneById(timeZone));
        List<DateTimeOffset> next = [];
        while (next.Count < count && expression.GetNextValidTimeAfter(next.Count == 0 ? after : next[^1]) is { } moment)
        {
            next.Add(moment);
        }

        return next;
    }
}

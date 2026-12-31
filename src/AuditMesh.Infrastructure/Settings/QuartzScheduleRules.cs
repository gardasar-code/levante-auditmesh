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
}

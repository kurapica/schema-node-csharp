using Quartz;
using SchemaNode.Attribute;
using SchemaNode.Context;
using SchemaNode.Property.Workflow;
using SchemaNode.Property.Core;
using static SchemaNode.Utility.WorkflowConstant;
using SchemaNode.Workflow;

// ReSharper disable UnusedAutoPropertyAccessor.Global

namespace SchemaNode.WorkflowNode.Control;

/// <summary>
/// The time schedule workflow node
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_CONTROL}.scheduler")]
[Meta<OfNodeKind>(NODE_KIND_WORKFLOW_NODE)]
[Meta<Forkable>(true)]
public class TimeScheduleWorkflow: BaseWorkflow,
    IWorkflowSession<JobKey>
{
    public async Task<JobKey?> ProcessAsync(WorkflowContext context, JobKey? jobKey, TimeSchedule schedule)
    {
        ISchedulerFactory factory = context.GetRequiredService<ISchedulerFactory>();
        IScheduler scheduler = await factory.GetScheduler().ConfigureAwait(false);
        try
        {
            if (jobKey != null) await scheduler.DeleteJob(jobKey).ConfigureAwait(false);
        }
        catch
        {
            // ignore
        }
        
        DateTimeOffset now = DateTimeOffset.UtcNow;
        
        if (schedule.Start is not null && schedule.Start > now.DateTime)
        {
            var waitUtilJob = JobBuilder.Create<WaitUntil>()
                .UsingJobData(new JobDataMap
                {
                    { "schedule", new ScheduleJobData(context, this, schedule) }
                })
                .WithIdentity($"{context.Id}-{Name}-waitUntil", "timeSchedule")
                .Build();
            
            var waitUntilTrigger = TriggerBuilder.Create()
                .StartAt(schedule.Start.Value)
                .Build();
            
            await scheduler.ScheduleJob(waitUtilJob, waitUntilTrigger).ConfigureAwait(false);
            return waitUtilJob.Key;
        }
        else if (schedule.End is not null && schedule.End <= now.DateTime)
        {
            context.Terminate(this);
            return null;
        }
        
        var timeJob = JobBuilder.Create<TimeJob>()
            .UsingJobData(new JobDataMap
            {
                { "schedule", new ScheduleJobData(context, this, schedule) }
            })
            .WithIdentity($"{context.Id}-{Name}-timeJob", "timeSchedule")
            .Build();

        var timeTrigger = schedule.End is not null
            ? TriggerBuilder.Create().WithCronSchedule(schedule.Cron)
                .EndAt(schedule.End.Value)
                .StartNow()
                .Build()
            : TriggerBuilder.Create().WithCronSchedule(schedule.Cron)
                .StartNow()
                .Build();
        await scheduler.ScheduleJob(timeJob, timeTrigger).ConfigureAwait(false);
        return timeJob.Key;
    }
    
    /// <inheritdoc />
    public async Task ReleaseSessionAsync(WorkflowContext context, JobKey? session)
    {
        if (session == null) return;
        ISchedulerFactory factory = context.GetRequiredService<ISchedulerFactory>();
        IScheduler scheduler = await factory.GetScheduler().ConfigureAwait(false);
        await scheduler.DeleteJob(session).ConfigureAwait(false);
    }
    
    /// <summary>
    /// The wait until job
    /// </summary>
    class WaitUntil: IJob
    {
        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            ScheduleJobData job = (ScheduleJobData)context.JobDetail.JobDataMap["schedule"]!;
            await context.Scheduler.DeleteJob(context.JobDetail.Key).ConfigureAwait(false);
            await job.Workflow.ProcessAsync(job.Context, context.JobDetail.Key, job.Schedule).ConfigureAwait(false);
        }
    }
    
    /// <summary>
    /// The time job
    /// </summary>
    class TimeJob: IJob
    {
        public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken = default)
        {
            ScheduleJobData job = (ScheduleJobData)context.JobDetail.JobDataMap["schedule"]!;
            if (!job.Workflow.Fork || job.Schedule.End is not null && job.Schedule.End <= DateTimeOffset.UtcNow.DateTime)
            {
                await context.Scheduler.DeleteJob(context.JobDetail.Key).ConfigureAwait(false);
                job.Context.Terminate(job.Workflow); // terminate the workflow
            }
            else
                job.Context.Done(job.Workflow); // continue to the next node
        }
    }
    
    record ScheduleJobData(WorkflowContext Context, TimeScheduleWorkflow Workflow, TimeSchedule Schedule);

}

/// <summary>
/// The time schedule definition
/// </summary>
[Meta<SchemaType>($"{NS_SYSTEM_WORKFLOW_CONTROL}.schedule")]
public class TimeSchedule
{
    /// <summary>
    /// The start time
    /// </summary>
    public DateTimeOffset? Start { get; set; }
    
    /// <summary>
    /// The end time
    /// </summary>
    public DateTimeOffset? End { get; set; }
    
    /// <summary>
    /// The cron expression
    /// </summary>
    [Meta<SchemaType>(typeof(Cron))]
    public string Cron { get; set; } = string.Empty;
}


/// <summary>
/// Represents the cron expression type for time scheduling.
/// </summary>
[Meta<SchemaType>(NS_SYSTEM_WORKFLOW_CRON)]
public class Cron : Scalar.String;
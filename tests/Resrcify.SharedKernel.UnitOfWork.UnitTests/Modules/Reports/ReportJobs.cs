using System.Threading;
using System.Threading.Tasks;
using Quartz;
using Resrcify.SharedKernel.Abstractions.Mediator;

namespace Resrcify.SharedKernel.UnitOfWork.UnitTests.Modules.Reports;

/// <summary>A job of the Reports test module.</summary>
internal sealed class ReportJob
    : IJob
{
    public ValueTask Execute(
        IJobExecutionContext context,
        CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;
}

/// <summary>A cron job of the Reports test module.</summary>
internal sealed class NightlyReportJob
    : IJob
{
    public ValueTask Execute(
        IJobExecutionContext context,
        CancellationToken cancellationToken = default)
        => ValueTask.CompletedTask;
}

/// <summary>A command of the Reports test module, sent by a command job.</summary>
internal sealed class SendReportCommand
    : ICommand;

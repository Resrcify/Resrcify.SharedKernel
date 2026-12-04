using System;
using Quartz;
using Resrcify.SharedKernel.Abstractions.Modules;

namespace Resrcify.SharedKernel.UnitOfWork.BackgroundJobs;

/// <summary>
/// Whether a job is scheduled in an app hosting modules: only when a listed module owns it (a command job, its
/// command). Without modules, every job is.
/// </summary>
internal static class ModuleJobs
{
    public static bool IsHosted<TJob>(IQuartzBuilder quartz)
        where TJob : IJob
    {
        var modules = quartz.Services.FindModuleScope();
        return modules is null || modules.Owns(OwnerOf(typeof(TJob)));
    }

    // SharedKernel's command jobs run their command: the command's module owns the job.
    private static Type OwnerOf(Type job)
        => job.IsGenericType && job.Assembly == typeof(ModuleJobs).Assembly
            ? job.GenericTypeArguments[0]
            : job;
}

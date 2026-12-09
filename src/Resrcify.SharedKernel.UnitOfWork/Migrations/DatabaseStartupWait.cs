using System;
using System.Data.Common;

namespace Resrcify.SharedKernel.UnitOfWork.Migrations;

/// <summary>
/// How long <see cref="MigrateOnStartupService{TContext}"/> waits for a database that doesn't accept connections yet:
/// a try every <see cref="Delay"/>, <see cref="MaxAttempts"/> tries (two minutes), before it migrates anyway.
/// </summary>
/// <remarks>
/// Containers started together (an engine's restart, a node's) reach the database while it is still starting: the
/// server not listening yet, or PostgreSQL's <c>57P03</c> ("the database system is starting up"). Migrating then fails
/// the start, and the pod restarts. Waiting it out is what a restart would do, without the restart.
/// </remarks>
internal static class DatabaseStartupWait
{
    /// <summary>The tries before migrating anyway (whose failure then fails the start).</summary>
    internal const int MaxAttempts = 60;

    /// <summary>The wait between two tries.</summary>
    internal static readonly TimeSpan Delay = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Whether <paramref name="failure"/> is one the database outgrows on its own: a <see cref="DbException"/> (itself
    /// or a cause) that says it is transient (Npgsql: the server not listening yet, starting up, a timeout). A wrong
    /// password or a database that doesn't exist yet (which migrating creates) is not.
    /// </summary>
    internal static bool IsStillStarting(Exception failure)
    {
        for (var cause = failure; cause is not null; cause = cause.InnerException)
        {
            if (cause is DbException { IsTransient: true })
                return true;
        }

        return false;
    }
}

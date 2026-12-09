using System.Data.Common;
using NSubstitute;

namespace Resrcify.SharedKernel.UnitOfWork.UnitTests.Models;

/// <summary>Database exceptions with a given <c>SQLSTATE</c>, as a provider raises them.</summary>
internal static class DbExceptions
{
    public static DbException WithSqlState(string? sqlState)
    {
        var exception = Substitute.For<DbException>();
        exception.SqlState.Returns(sqlState);
        return exception;
    }

    /// <summary>A failure the provider calls transient (<see cref="DbException.IsTransient"/>), e.g. a server still starting.</summary>
    public static DbException Transient(string message)
    {
        var exception = Substitute.For<DbException>();
        exception.Message.Returns(message);
        exception.IsTransient.Returns(true);
        return exception;
    }
}

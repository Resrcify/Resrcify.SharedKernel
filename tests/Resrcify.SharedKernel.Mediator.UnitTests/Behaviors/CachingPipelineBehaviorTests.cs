using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Resrcify.SharedKernel.Abstractions.Caching;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.Mediator.Behaviors;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.Mediator.UnitTests.Behaviors;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public class CachingPipelineBehaviorTests
{
    private readonly ICachingService _cachingService = Substitute.For<ICachingService>();
    private readonly ILogger<CachingPipelineBehavior<MockCachingQuery, Result>> _logger = Substitute.For<ILogger<CachingPipelineBehavior<MockCachingQuery, Result>>>();
    private readonly CachingPipelineBehavior<MockCachingQuery, Result> _behavior;

    public CachingPipelineBehaviorTests()
        => _behavior = new CachingPipelineBehavior<MockCachingQuery, Result>(_cachingService, _logger);

    [Fact]
    public async Task Handle_ShouldProceedToNext_WhenCacheKeyIsEmpty()
    {
        // Arrange
        var request = new MockCachingQuery("", TimeSpan.FromMinutes(60));
        var response = Result.Success();
        var cancellationToken = CancellationToken.None;
        Task<Result> next(CancellationToken cancellationToken = default) => Task.FromResult(response);

        _cachingService.GetAsync<CachedResponse<Result>>(Arg.Any<string>(), Arg.Any<CancellationToken>())!
            .Returns(Task.FromResult<CachedResponse<Result>>(null!));

        // Act
        var result = await _behavior.Handle(request, next, cancellationToken);

        // Assert
        await _cachingService.DidNotReceiveWithAnyArgs().GetAsync<CachedResponse<Result>>(null!, cancellationToken);

        _logger
            .ReceivedCalls()
            .Select(call => call.GetArguments())
            .Count(callArguments => callArguments[0]!.Equals(LogLevel.Information))
            .ShouldBe(1);

        result
            .ShouldBe(response);
    }

    [Fact]
    public async Task Handle_ShouldReturnCachedResponse_WhenCacheHitOccurs()
    {
        //Arrange
        var request = new MockCachingQuery("valid-key", TimeSpan.FromMinutes(60));
        var response = Result.Success();
        var cancellationToken = CancellationToken.None;
        Task<Result> next(CancellationToken cancellationToken = default) => Task.FromResult(response);
        _cachingService.GetAsync<CachedResponse<Result>>(request.CacheKey!, Arg.Any<CancellationToken>())!
            .Returns(Task.FromResult(new CachedResponse<Result>(response)));

        // Act
        var result = await _behavior.Handle(request, next, cancellationToken);

        //Assert
        _logger
            .ReceivedCalls()
            .Select(call => call.GetArguments())
            .Count(callArguments => callArguments[0]!.Equals(LogLevel.Information))
            .ShouldBe(1);

        result
            .ShouldBe(response);
    }

    [Fact]
    public async Task Handle_ShouldCacheResponse_WhenCacheMissAndSuccessfulResult()
    {
        //Arrange
        var request = new MockCachingQuery("valid-key", TimeSpan.FromMinutes(60));
        var response = Result.Success();
        var cancellationToken = CancellationToken.None;
        Task<Result> next(CancellationToken cancellationToken = default) => Task.FromResult(response);

        _cachingService.GetAsync<CachedResponse<Result>>(request.CacheKey!, Arg.Any<CancellationToken>())!
            .Returns(Task.FromResult<CachedResponse<Result>>(null!));

        //Act
        var result = await _behavior.Handle(request, next, cancellationToken);

        //Assert
        await _cachingService
            .Received(1)
            .GetAsync<CachedResponse<Result>>(request.CacheKey!, cancellationToken);

        // Cached for Expiration from now, not kept alive by reads (sliding).
        await _cachingService
            .Received(1)
            .SetForAsync(request.CacheKey!, Arg.Is<CachedResponse<Result>>(cached => cached.Response == response), request.Expiration, cancellationToken);
        _cachingService.ReceivedCalls()
            .Count(call => call.GetMethodInfo().Name == nameof(ICachingService.SetSlidingAsync))
            .ShouldBe(0);

        _logger
            .ReceivedCalls()
            .Select(call => call.GetArguments())
            .Count(callArguments => callArguments[0]!.Equals(LogLevel.Information))
            .ShouldBe(1);

        result
            .ShouldBe(response);
    }

    [Fact]
    public async Task Handle_ShouldCacheForTheLongestKept_WhenExpirationIsLonger()
    {
        // 3.x's TimeSpan.MaxValue meant "keep it": kept for the longest a cache keeps anything, not refused after the
        // handler ran.
        var request = new MockCachingQuery("valid-key", TimeSpan.MaxValue);
        var response = Result.Success();
        var handled = 0;
        Task<Result> next(CancellationToken cancellationToken = default)
        {
            handled++;
            return Task.FromResult(response);
        }
        _cachingService.GetAsync<CachedResponse<Result>>(request.CacheKey!, Arg.Any<CancellationToken>())!
            .Returns(Task.FromResult<CachedResponse<Result>>(null!));

        var result = await _behavior.Handle(request, next, CancellationToken.None);

        result.ShouldBe(response);
        handled.ShouldBe(1);
        await _cachingService
            .Received(1)
            .SetForAsync(request.CacheKey!, Arg.Is<CachedResponse<Result>>(cached => cached.Response == response), ICachingService.MaxLifetime, CancellationToken.None);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Handle_ShouldNeitherReadNorWriteTheCache_WhenExpirationIsNotPositive(int minutes)
    {
        //Arrange
        var request = new MockCachingQuery("valid-key", TimeSpan.FromMinutes(minutes));
        var response = Result.Success();
        Task<Result> next(CancellationToken cancellationToken = default) => Task.FromResult(response);

        //Act
        var result = await _behavior.Handle(request, next, CancellationToken.None);

        //Assert
        result.ShouldBe(response);
        _cachingService.ReceivedCalls().ShouldBeEmpty();
    }

    [SuppressMessage(
        "Maintainability",
        "CA1515:Consider making public types internal",
        Justification = "NSubstitute (which uses Castle DynamicProxy) cannot generate a mock of a type containing inaccessible generic parameters")]
    [SuppressMessage(
        "Performance",
        "CA1515:Consider making public types internal",
        Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
    public sealed class MockCachingQuery(string? CacheKey, TimeSpan Expiration) : ICachingQuery<MockCachingQuery>
    {
        public string? CacheKey { get; set; } = CacheKey;
        public TimeSpan Expiration { get; set; } = Expiration;
    }
}
using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Resrcify.SharedKernel.Abstractions.Mediator;
using Resrcify.SharedKernel.IntegrationTesting.Requests;
using Resrcify.SharedKernel.Mediator.Extensions;
using Resrcify.SharedKernel.Results.Primitives;
using Shouldly;
using Xunit;

namespace Resrcify.SharedKernel.IntegrationTesting.UnitTests.Requests;

[SuppressMessage(
    "Performance",
    "CA1515:Consider making public types internal",
    Justification = "xUnit analyzer requires test classes to remain public for discovery in this project")]
public sealed class RequestPipelineServiceCollectionExtensionsTests
{
    private readonly Steps _steps = new();

    [Fact]
    public async Task RecordHandledRequests_ShouldRecordEachRequest_WithItsAnswer_InTheOrderTheyFinished()
    {
        var handled = new HandledRequests();
        await using var provider = Build(services => services.RecordHandledRequests(handled));
        var sender = provider.GetRequiredService<ISender>();

        await sender.Send(new Rename("first"), TestContext.Current.CancellationToken);
        await sender.Send(new Count(), TestContext.Current.CancellationToken);

        handled.All.Select(entry => entry.Request).ShouldBe([new Rename("first"), new Count()]);
        handled.All[1].Response.ShouldBeOfType<Result<int>>().Value.ShouldBe(7);
        handled.All.ShouldAllBe(entry => entry.Exception == null);
    }

    [Fact]
    public async Task RecordHandledRequests_ShouldRecordOutsideEveryOtherBehavior_ByDefault()
    {
        var handled = new HandledRequests();
        await using var provider = Build(services => services.RecordHandledRequests(handled));

        await provider.GetRequiredService<ISender>().Send(new Rename("first"), TestContext.Current.CancellationToken);

        // The recorder entered before the service's behavior and left after it: the request's whole effect is done.
        _steps.All.ShouldBe(["behavior entered, recorder: Entered", "handler", "behavior left, recorder: Entered"]);
        handled.StepsOf<Rename>().ShouldBe([HandlingStep.Entered, HandlingStep.Left]);
    }

    [Fact]
    public async Task RecordHandledRequests_ShouldRecordRightAroundTheHandler_WhenInnermost()
    {
        var handled = new HandledRequests();
        await using var provider = Build(services => services.RecordHandledRequests(handled, HandledRequestsPosition.Innermost));

        await provider.GetRequiredService<ISender>().Send(new Rename("first"), TestContext.Current.CancellationToken);

        _steps.All.ShouldBe(["behavior entered, recorder: ", "handler", "behavior left, recorder: Entered+Left"]);
        handled.StepsOf<Rename>().ShouldBe([HandlingStep.Entered, HandlingStep.Left]);
    }

    [Fact]
    public async Task WaitForAsync_ShouldWaitForTheCountOfMatchingRequests()
    {
        var handled = new HandledRequests();
        await using var provider = Build(services => services.RecordHandledRequests(handled));
        var sender = provider.GetRequiredService<ISender>();

        var twoNamedB = handled.WaitForAsync<Rename>(rename => rename.Name == "b", count: 2);
        await sender.Send(new Rename("a"), TestContext.Current.CancellationToken);
        await sender.Send(new Rename("b"), TestContext.Current.CancellationToken);
        twoNamedB.IsCompleted.ShouldBeFalse();
        await sender.Send(new Rename("b"), TestContext.Current.CancellationToken);

        (await twoNamedB).Select(entry => entry.Request).ShouldBe([new Rename("b"), new Rename("b")]);
        (await handled.WaitForAsync<Rename>()).Single().Request.ShouldBe(new Rename("a"));
    }

    [Fact]
    public async Task WaitUntilEnteredAsync_ShouldCompleteWhileTheRequestIsInItsHandler()
    {
        var handled = new HandledRequests();
        var release = new TaskCompletionSource<Result>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var provider = Build(
            services => services
                .AddSingleton(release)
                .RecordHandledRequests(handled, HandledRequestsPosition.Innermost));

        var sent = provider.GetRequiredService<ISender>().Send(new Wait(), TestContext.Current.CancellationToken);
        var entered = await handled.WaitUntilEnteredAsync<Wait>();

        entered.ShouldBe(new Wait());
        sent.IsCompleted.ShouldBeFalse();
        handled.StepsOf<Wait>().ShouldBe([HandlingStep.Entered]);
        release.SetResult(Result.Success());
        await sent;
        handled.StepsOf<Wait>().ShouldBe([HandlingStep.Entered, HandlingStep.Left]);
    }

    [Fact]
    public async Task ThrowFor_ShouldThrowInPlaceOfTheHandler_InsideTheServicesBehaviors_AndBeRecorded()
    {
        var handled = new HandledRequests();
        var failure = new TimeoutException("The database didn't answer.");
        await using var provider = Build(services => services
            .RecordHandledRequests(handled)
            .ThrowFor<Rename>(failure));
        var sender = provider.GetRequiredService<ISender>();

        var thrown = await Should.ThrowAsync<TimeoutException>(() => sender.Send(new Rename("first")));
        await sender.Send(new Count(), TestContext.Current.CancellationToken);

        thrown.ShouldBeSameAs(failure);
        _steps.All.Count(step => step == "handler").ShouldBe(1);
        _steps.All.Count(step => step.StartsWith("behavior left", StringComparison.Ordinal)).ShouldBe(2);
        handled.All[0].Exception.ShouldBeSameAs(failure);
        handled.All[0].Response.ShouldBeNull();
    }

    [Fact]
    public async Task ThrowFor_ShouldMakeTheExceptionFromTheRequest_AndCoverValueTaskHandlers()
    {
        await using var provider = Build(services => services
            .ThrowFor<Rename>(rename => new InvalidOperationException($"No rename to {rename.Name}."))
            .ThrowFor<Ping>(new InvalidOperationException("No ping.")));
        var sender = provider.GetRequiredService<ISender>();

        (await Should.ThrowAsync<InvalidOperationException>(() => sender.Send(new Rename("x")))).Message.ShouldBe("No rename to x.");
        (await Should.ThrowAsync<InvalidOperationException>(() => sender.Send(new Ping()))).Message.ShouldBe("No ping.");
    }

    [Fact]
    public async Task RecordHandledRequests_ShouldRecordValueTaskHandlers()
    {
        var handled = new HandledRequests();
        await using var provider = Build(services => services.RecordHandledRequests(handled));

        await provider.GetRequiredService<ISender>().Send(new Ping(), TestContext.Current.CancellationToken);

        handled.All.Single().Response.ShouldBe("pong");
    }

    private ServiceProvider Build(Action<IServiceCollection> configureTestServices)
    {
        var services = new ServiceCollection();
        services.AddSingleton(_steps);
        services.AddMediator(mediator =>
        {
            mediator.RegisterServicesFromAssemblies(typeof(RequestPipelineServiceCollectionExtensionsTests).Assembly);
            mediator.AddOpenBehavior(typeof(ServiceBehavior<,>));
        });
        configureTestServices(services);
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    internal sealed class Steps
    {
        private readonly ConcurrentQueue<string> _all = new();

        public string[] All => [.. _all];

        public void Add(string step)
            => _all.Enqueue(step);
    }

    internal sealed record Rename(string Name) : ICommand;

    internal sealed record Count : IQuery<int>;

    internal sealed record Wait : ICommand;

    internal sealed record Ping : IRequest<string>;

    internal sealed class RenameHandler(Steps steps) : ICommandHandler<Rename>
    {
        public Task<Result> Handle(Rename request, CancellationToken cancellationToken)
        {
            steps.Add("handler");
            return Task.FromResult(Result.Success());
        }
    }

    internal sealed class CountHandler(Steps steps) : IQueryHandler<Count, int>
    {
        public Task<Result<int>> Handle(Count request, CancellationToken cancellationToken)
        {
            steps.Add("handler");
            return Task.FromResult(Result.Success(7));
        }
    }

    internal sealed class WaitHandler(TaskCompletionSource<Result> release) : ICommandHandler<Wait>
    {
        public Task<Result> Handle(Wait request, CancellationToken cancellationToken)
            => release.Task;
    }

    internal sealed class PingHandler : IValueTaskRequestHandler<Ping, string>
    {
        public ValueTask<string> Handle(Ping request, CancellationToken cancellationToken)
            => ValueTask.FromResult("pong");
    }

    // The service's own behavior: notes where the recorder (when there is one) was as it entered and as it left.
    internal sealed class ServiceBehavior<TRequest, TResponse>(Steps steps, IServiceProvider services)
        : IPipelineBehavior<TRequest, TResponse>
        where TRequest : notnull
    {
        public async Task<TResponse> Handle(
            TRequest request,
            RequestHandlerDelegate<TResponse> next,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(next);
            var handled = services.GetService<HandledRequests>();
            steps.Add($"behavior entered, recorder: {Recorder(handled)}");
            try
            {
                return await next(cancellationToken);
            }
            finally
            {
                steps.Add($"behavior left, recorder: {Recorder(handled)}");
            }
        }

        private static string Recorder(HandledRequests? handled)
            => handled is null
                ? "none"
                : string.Join("+", handled.StepsOf<TRequest>());
    }
}

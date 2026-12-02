using DesignPatterns.Behavioral;

namespace DesignPatterns.Tests.Behavioral;

public sealed class TransitionOutcomeTests
{
    private enum State { Draft, Placed }
    private enum Trigger { Place }

    [Fact]
    public async Task MissingEdgeAndRejectedGuard_HaveDistinctOutcomes()
    {
        var calls = new List<string>();
        var table = new TransitionTableBuilder<State, Trigger>().WithInitial(State.Draft)
            .Add(State.Draft, Trigger.Place, State.Placed,
                guard: (_, _) => { calls.Add("guard"); return false; },
                onExitSync: (_, _, _) => calls.Add("exit"),
                onEnterSync: (_, _, _) => calls.Add("enter"))
            .Build();

        var missing = await table.TryTransitionDetailedAsync(State.Placed, Trigger.Place);
        Assert.Equal(new NoMatchingEdge<State, Trigger>(State.Placed, Trigger.Place), missing.Value);
        Assert.Empty(calls);

        var rejected = await table.TryTransitionDetailedAsync(State.Draft, Trigger.Place);
        Assert.Equal(new GuardRejected<State, Trigger>(State.Draft, Trigger.Place, State.Placed), rejected.Value);
        Assert.Equal(new[] { "guard" }, calls);

        var missingTrace = await table.TryTransitionTracedAsync(State.Placed, Trigger.Place, default);
        var rejectedTrace = await table.TryTransitionTracedAsync(State.Draft, Trigger.Place, default);
        Assert.Equal(missingTrace, rejectedTrace);
        Assert.Equal(missingTrace.GetHashCode(), rejectedTrace.GetHashCode());
        var (succeeded, next, exit, enter, error) = rejectedTrace;
        Assert.Equal((false, default(State), true, true, (Exception?)null), (succeeded, next, exit, enter, error));
    }

    [Theory]
    [InlineData(null, null, false, false)]
    [InlineData("guard", TransitionStage.Guard, false, false)]
    [InlineData("exit", TransitionStage.Exit, false, false)]
    [InlineData("async exit", TransitionStage.Exit, false, true)]
    [InlineData("enter", TransitionStage.Enter, true, false)]
    [InlineData("async enter", TransitionStage.Enter, true, true)]
    public async Task AttemptRunsEachCallbackOnceUpToTheFailure(
        string? failingCallback, TransitionStage? stage, bool exitCompleted, bool syncCompleted)
    {
        var error = new InvalidOperationException("Callback failed");
        var calls = new List<string>();
        void Record(string callback)
        {
            calls.Add(callback);
            if (callback == failingCallback)
            {
                throw error;
            }
        }

        var table = new TransitionTableBuilder<State, Trigger>().WithInitial(State.Draft)
            .Add(State.Draft, Trigger.Place, State.Placed,
                guard: (_, _) => { Record("guard"); return true; },
                onExitSync: (_, _, _) => Record("exit"),
                onExitAsync: async (_, _, _, _) => { await Task.Yield(); Record("async exit"); },
                onEnterSync: (_, _, _) => Record("enter"),
                onEnterAsync: async (_, _, _, _) => { await Task.Yield(); Record("async enter"); })
            .Build();

        var result = await table.TryTransitionDetailedAsync(State.Draft, Trigger.Place);
        string[] sequence = ["guard", "exit", "async exit", "enter", "async enter"];
        if (stage is null)
        {
            Assert.Equal(new Transitioned<State, Trigger>(State.Draft, Trigger.Place, State.Placed), result.Value);
            Assert.Equal(sequence, calls);
            return;
        }

        var fault = Assert.IsType<TransitionFaulted<State, Trigger>>(result.Value);
        Assert.Equal((State.Draft, Trigger.Place, State.Placed), (fault.From, fault.Trigger, fault.To));
        Assert.Same(error, fault.Exception);
        Assert.Equal(stage, fault.Stage);
        Assert.Equal(exitCompleted, fault.OnExitCompleted);
        Assert.Equal(syncCompleted, fault.SynchronousActionCompleted);
        Assert.Equal(sequence.Take(Array.IndexOf(sequence, failingCallback) + 1), calls);
    }

    [Fact]
    public async Task PreCanceledTokenStopsBeforeGuard()
    {
        var calls = 0;
        var table = new TransitionTableBuilder<State, Trigger>().WithInitial(State.Draft)
            .Add(State.Draft, Trigger.Place, State.Placed, guard: (_, _) => ++calls > 0).Build();
        var token = new CancellationToken(canceled: true);
        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            table.TryTransitionDetailedAsync(State.Draft, Trigger.Place, token).AsTask());
        Assert.Equal(token, error.CancellationToken);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task CallerCancellationPropagatesWhileTracedApiStillCapturesIt()
    {
        using var source = new CancellationTokenSource();
        var error = new OperationCanceledException(source.Token);
        var table = new TransitionTableBuilder<State, Trigger>().WithInitial(State.Draft)
            .Add(State.Draft, Trigger.Place, State.Placed, onEnterAsync: (_, _, _, token) =>
            {
                Assert.Equal(source.Token, token);
                source.Cancel();
                throw error;
            }).Build();

        Assert.Same(error, await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            table.TryTransitionDetailedAsync(State.Draft, Trigger.Place, source.Token).AsTask()));
        var trace = await table.TryTransitionTracedAsync(State.Draft, Trigger.Place, source.Token);
        Assert.Same(error, trace.Exception);
        Assert.True(trace.OnExitCompleted);
        Assert.False(trace.OnEnterCompleted);
        Assert.Same(error, await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            table.TryTransitionAsync(State.Draft, Trigger.Place, source.Token).AsTask()));
    }

    [Fact]
    public async Task UnrelatedCancellationIsAStageFault()
    {
        using var caller = new CancellationTokenSource();
        var error = new OperationCanceledException(new CancellationToken(canceled: true));
        var table = new TransitionTableBuilder<State, Trigger>().WithInitial(State.Draft)
            .Add(State.Draft, Trigger.Place, State.Placed, guard: (_, _) =>
            {
                caller.Cancel();
                throw error;
            }).Build();
        var result = await table.TryTransitionDetailedAsync(State.Draft, Trigger.Place, caller.Token);
        var fault = Assert.IsType<TransitionFaulted<State, Trigger>>(result.Value);
        Assert.Equal(TransitionStage.Guard, fault.Stage);
        Assert.Same(error, fault.Exception);
    }

    [Fact]
    public async Task LegacyTableWithoutDetailsKeepsItsContract()
    {
        ITransitionTable<State, Trigger> table = new EmptyTable();
        Assert.False(table.TryTransition(State.Draft, Trigger.Place, out _));
        Assert.False((await table.TryTransitionTracedAsync(State.Draft, Trigger.Place, default)).Succeeded);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            table.TryTransitionDetailedAsync(State.Draft, Trigger.Place).AsTask());
    }

    // A third-party implementation of the original interface may return a default trace.
    private sealed class EmptyTable : ITransitionTable<State, Trigger>
    {
        public State InitialState => State.Draft;
        public bool TryTransition(State current, Trigger trigger, out State next)
        {
            next = default;
            return false;
        }

        public ValueTask<TransitionResult<State>> TryTransitionAsync(State current, Trigger trigger, CancellationToken token) => default;
        public ValueTask<TransitionTrace<State>> TryTransitionTracedAsync(State current, Trigger trigger, CancellationToken token) => default;
        public IReadOnlyList<Trigger> GetAllowedTriggers(State current) => Array.Empty<Trigger>();
        public bool CanTransitionFrom(State current) => false;
    }

    [Fact]
    public void DefaultUnionHasNoValue() => Assert.Null(default(TransitionOutcome<State, Trigger>).Value);
}

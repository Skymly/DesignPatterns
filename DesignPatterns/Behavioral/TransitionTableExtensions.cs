using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;

namespace DesignPatterns.Behavioral;

/// <summary>
/// Convenience extensions for <see cref="ITransitionTable{TState,TTrigger}"/>.
/// </summary>
public static class TransitionTableExtensions
{
    /// <summary>
    /// Attempts one transition and reports the matched edge, guard decision or callback failure.
    /// Works with tables returned by the builder and generated tables that forward their traces.
    /// </summary>
    /// <remarks>A pre-canceled token stops the attempt before lookup. During execution cancellation
    /// is cooperative. A callback that throws for the supplied, canceled token propagates its
    /// original exception. Other callback exceptions are returned as faults.</remarks>
    /// <exception cref="ArgumentNullException">The table is null.</exception>
    /// <exception cref="OperationCanceledException">The caller canceled the attempt.</exception>
    /// <exception cref="NotSupportedException">The table returned a trace without execution details.</exception>
    public static async ValueTask<TransitionOutcome<TState, TTrigger>> TryTransitionDetailedAsync<TState, TTrigger>(
        this ITransitionTable<TState, TTrigger> table,
        TState current,
        TTrigger trigger,
        CancellationToken cancellationToken = default)
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        if (table is null)
        {
            throw new ArgumentNullException(nameof(table));
        }

        cancellationToken.ThrowIfCancellationRequested();
        var trace = await table.TryTransitionTracedAsync(current, trigger, cancellationToken).ConfigureAwait(false);
        if (trace.Exception is OperationCanceledException canceled && cancellationToken.IsCancellationRequested &&
            canceled.CancellationToken == cancellationToken)
        {
            ExceptionDispatchInfo.Capture(canceled).Throw();
        }

        return trace.Disposition switch
        {
            TransitionDisposition.Transitioned => new(new Transitioned<TState, TTrigger>(current, trigger, trace.Target)),
            TransitionDisposition.NoMatchingEdge => new(new NoMatchingEdge<TState, TTrigger>(current, trigger)),
            TransitionDisposition.GuardRejected => new(new GuardRejected<TState, TTrigger>(current, trigger, trace.Target)),
            TransitionDisposition.Faulted => new(new TransitionFaulted<TState, TTrigger>(
                current, trigger, trace.Target, trace.FailedStage, trace.Exception!, trace.SynchronousActionCompleted)),
            _ => throw new NotSupportedException("The transition table did not provide the details of this attempt."),
        };
    }

    /// <summary>
    /// Resolves the next state for <paramref name="current"/> and <paramref name="trigger"/>.
    /// </summary>
    /// <exception cref="ArgumentNullException">When <paramref name="table"/> is null.</exception>
    /// <exception cref="InvalidTransitionException">When the transition is not registered.</exception>
    public static TState Transition<TState, TTrigger>(
        this ITransitionTable<TState, TTrigger> table,
        TState current,
        TTrigger trigger)
        where TState : struct, Enum
        where TTrigger : struct, Enum
    {
        if (table is null)
        {
            throw new ArgumentNullException(nameof(table));
        }

        if (table.TryTransition(current, trigger, out var next))
        {
            return next;
        }

        throw InvalidTransitionException.ForTransition(current, trigger);
    }
}

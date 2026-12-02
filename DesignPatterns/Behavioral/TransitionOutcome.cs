using System;
using System.Runtime.CompilerServices;

namespace DesignPatterns.Behavioral;

/// <summary>
/// Outcome of one detailed transition attempt. The default value has a null <see cref="Value"/>
/// and represents an uninitialized outcome. Match each case and handle null for a default value.
/// </summary>
[Union]
public readonly struct TransitionOutcome<TState, TTrigger>
    where TState : struct, Enum
    where TTrigger : struct, Enum
{
    /// <summary>Creates a successful outcome.</summary>
    public TransitionOutcome(Transitioned<TState, TTrigger> value) => Value = value;

    /// <summary>Creates an outcome for a missing edge.</summary>
    public TransitionOutcome(NoMatchingEdge<TState, TTrigger> value) => Value = value;

    /// <summary>Creates an outcome for a guard that rejected a matched edge.</summary>
    public TransitionOutcome(GuardRejected<TState, TTrigger> value) => Value = value;

    /// <summary>Creates an outcome for a callback that threw.</summary>
    public TransitionOutcome(TransitionFaulted<TState, TTrigger> value) => Value = value;

    /// <summary>The outcome case, or null for an uninitialized union.</summary>
    public object? Value { get; }
}

/// <summary>All callbacks for the edge from <paramref name="From"/> to <paramref name="To"/> completed.</summary>
public sealed record Transitioned<TState, TTrigger>(TState From, TTrigger Trigger, TState To)
    where TState : struct, Enum
    where TTrigger : struct, Enum;

/// <summary>No outgoing edge from <paramref name="From"/> matched <paramref name="Trigger"/>.</summary>
public sealed record NoMatchingEdge<TState, TTrigger>(TState From, TTrigger Trigger)
    where TState : struct, Enum
    where TTrigger : struct, Enum;

/// <summary>The edge matched, but its guard rejected the transition to <paramref name="To"/>.</summary>
public sealed record GuardRejected<TState, TTrigger>(TState From, TTrigger Trigger, TState To)
    where TState : struct, Enum
    where TTrigger : struct, Enum;

/// <summary>A callback threw while attempting a matched edge.</summary>
/// <param name="From">The source state.</param>
/// <param name="Trigger">The trigger supplied to the table.</param>
/// <param name="To">The target of the matched edge.</param>
/// <param name="Stage">The stage whose callback threw.</param>
/// <param name="Exception">The original exception thrown by the callback.</param>
/// <param name="SynchronousActionCompleted">True when the synchronous action in the failing stage
/// returned successfully before that stage's asynchronous action threw.</param>
public sealed record TransitionFaulted<TState, TTrigger>(
    TState From, TTrigger Trigger, TState To, TransitionStage Stage, Exception Exception, bool SynchronousActionCompleted)
    where TState : struct, Enum
    where TTrigger : struct, Enum
{
    /// <summary>True when execution passed the entire exit stage, including an empty exit stage.</summary>
    public bool OnExitCompleted => Stage == TransitionStage.Enter;
}

/// <summary>The stage of a matched transition in which a callback failed.</summary>
public enum TransitionStage
{
    /// <summary>Evaluating the guard.</summary>
    Guard,
    /// <summary>Leaving the source state.</summary>
    Exit,
    /// <summary>Entering the target state.</summary>
    Enter,
}

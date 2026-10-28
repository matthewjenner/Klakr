namespace Klakr.Core.Steps;

/// <summary>
/// How a <see cref="LoopStep"/> schedules its children - the "sequence type".
/// </summary>
public enum SequenceType
{
    /// <summary>Run every child top-to-bottom, then repeat.</summary>
    Sequential,

    /// <summary>
    /// A cascading priority list: each cycle runs the first child, then the first two, then the
    /// first three, ... (<c>1, 12, 123, ...</c>), so children higher in the list run more often.
    /// </summary>
    Priority,

    /// <summary>The <see cref="Priority"/> cascade mirrored from the bottom (<c>4, 43, 432, ...</c>).</summary>
    ReversePriority,

    /// <summary>Run each child <c>BurstCount</c> times before moving to the next, then repeat.</summary>
    Burst,
}

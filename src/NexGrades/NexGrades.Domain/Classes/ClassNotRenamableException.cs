using NexGrades.Data.Entities;
using NexGrades.Domain.Exceptions;

namespace NexGrades.Domain.Classes;

/// <summary>
/// Thrown when a class instance is renamed although it is no longer Active. A rolled-forward or archived class keeps
/// its historic name. A subtype of <see cref="InvariantViolationException"/> so the UI can word the two cases
/// (rolled forward, archived) differently from other rejected input.
/// </summary>
/// <remarks>Creates the exception for a class instance in a status that cannot be renamed.</remarks>
/// <param name="classInstanceId">The class instance that was to be renamed.</param>
/// <param name="status">The status that makes the rename impossible.</param>
public sealed class ClassNotRenamableException(int classInstanceId, ClassInstanceStatus status) : InvariantViolationException(
        $"Class instance {classInstanceId} is {status}; " +
            "a rolled-forward or archived class keeps its historic name.")
{

    /// <summary>The status of the class instance, which is never <see cref="ClassInstanceStatus.Active"/>.</summary>
    public ClassInstanceStatus Status { get; } = status;
}

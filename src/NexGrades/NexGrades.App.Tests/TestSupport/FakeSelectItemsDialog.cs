using NexGrades.App.Core.SelectItems;

namespace NexGrades.App.Tests.TestSupport;

/// <summary>
/// An <see cref="ISelectItemsDialogService"/> that shows nothing, records each request and answers with a fixed list of
/// ids (<see langword="null"/> stands for a skipped dialog). <see cref="OnAsk"/> runs while the dialog is "open", so a
/// test can change the database the way another instance of the app could.
/// </summary>
/// <param name="answer">The ids the fake teacher ticks, or <see langword="null"/> when the dialog is skipped.</param>
public sealed class FakeSelectItemsDialog(IReadOnlyList<int>? answer) : ISelectItemsDialogService
{
    /// <summary>The requests the dialog was asked to show, in order.</summary>
    public IList<SelectItemsRequest> Requests { get; } = [];

    /// <summary>Runs after the request is recorded and before the answer is returned.</summary>
    public Func<Task>? OnAsk { get; set; }

    /// <inheritdoc />
    public async Task<IReadOnlyList<int>?> AskAsync(SelectItemsRequest request, CancellationToken cancellationToken = default)
    {
        Requests.Add(request);
        if (OnAsk is not null)
        {
            await OnAsk();
        }

        return answer;
    }
}

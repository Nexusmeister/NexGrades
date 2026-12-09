using System.Reflection;
using Wpf.Ui;
using Wpf.Ui.Controls;

namespace NexGrades.App.Tests.TestSupport;

/// <summary>
/// An <see cref="IContentDialogService"/> built on <see cref="DispatchProxy"/> that shows nothing, counts how often
/// a dialog was requested and answers every dialog with <see cref="Answer"/>.
/// </summary>
public class FakeContentDialogService : DispatchProxy
{
    private int _shown;

    /// <summary>The button the fake user presses in every dialog.</summary>
    public ContentDialogResult Answer { get; set; } = ContentDialogResult.None;

    /// <summary>How many dialogs were requested.</summary>
    public int Shown => Volatile.Read(ref _shown);

    /// <summary>The dialogs that were requested, in order.</summary>
    public IList<ContentDialog> Dialogs { get; } = [];

    /// <summary>When set, a request for a dialog throws it instead of answering.</summary>
    public Exception? Failure { get; set; }

    /// <summary>When set, decides the answer for a dialog (and may change its view model first), instead of <see cref="Answer"/>.</summary>
    public Func<ContentDialog, ContentDialogResult>? Responder { get; set; }

    public static (IContentDialogService Service, FakeContentDialogService Fake) Create(ContentDialogResult answer)
    {
        var proxy = Create<IContentDialogService, FakeContentDialogService>();
        var fake = (FakeContentDialogService)(object)proxy;
        fake.Answer = answer;
        return (proxy, fake);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            return null;
        }

        var returnType = targetMethod.ReturnType;
        if (returnType == typeof(Task<ContentDialogResult>))
        {
            Interlocked.Increment(ref _shown);
            if (Failure is not null)
            {
                throw Failure;
            }

            if (args is { Length: > 0 } && args[0] is ContentDialog dialog)
            {
                Dialogs.Add(dialog);
                return Task.FromResult(Responder?.Invoke(dialog) ?? Answer);
            }

            return Task.FromResult(Answer);
        }

        if (targetMethod.Name == "GetDialogHostEx" && returnType.IsAssignableFrom(typeof(ContentDialogHost)))
        {
            return new ContentDialogHost();
        }

        if (returnType == typeof(Task))
        {
            return Task.CompletedTask;
        }

        return returnType.IsValueType && returnType != typeof(void) ? Activator.CreateInstance(returnType) : null;
    }
}

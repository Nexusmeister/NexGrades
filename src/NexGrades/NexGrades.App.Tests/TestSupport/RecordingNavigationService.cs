using System.Reflection;
using Wpf.Ui;

namespace NexGrades.App.Tests.TestSupport;

/// <summary>
/// An <see cref="INavigationService"/> built on <see cref="DispatchProxy"/> that records the page types passed to
/// <c>NavigateWithHierarchy(Type)</c> and reports success; every other member returns its default.
/// </summary>
public class RecordingNavigationService : DispatchProxy
{
    private readonly List<Type> _navigated = [];

    /// <summary>The page types navigated to, in order.</summary>
    public IReadOnlyList<Type> Navigated
    {
        get
        {
            lock (_navigated)
            {
                return [.. _navigated];
            }
        }
    }

    public static (INavigationService Service, RecordingNavigationService Fake) Create()
    {
        var proxy = Create<INavigationService, RecordingNavigationService>();
        return (proxy, (RecordingNavigationService)(object)proxy);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod is null)
        {
            return null;
        }

        if (targetMethod.Name == nameof(INavigationService.NavigateWithHierarchy) && args is [Type page, ..])
        {
            lock (_navigated)
            {
                _navigated.Add(page);
            }

            return true;
        }

        return targetMethod.ReturnType is { IsValueType: true } type && type != typeof(void) ? Activator.CreateInstance(type) : null;
    }
}

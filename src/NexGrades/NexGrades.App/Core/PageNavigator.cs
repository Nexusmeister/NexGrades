using System.Diagnostics.CodeAnalysis;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using Wpf.Ui;
using Wpf.Ui.Abstractions.Controls;

namespace NexGrades.App.Core;

/// <summary>
/// Opens a page and hands a parameter to its view model, which receives it in
/// <see cref="ViewModel.OnNavigatedToAsync(object?)"/>. It replaces per-page "edit request" singletons.
/// It also guards leaving the current page: the shell asks it on every navigation and on the back button, and
/// it consults <see cref="ViewModel.CanLeaveAsync(CancellationToken)"/> of the page being left.
/// </summary>
public sealed partial class PageNavigator
{
    private readonly INavigationService _navigation;
    private readonly ILogger<PageNavigator> _logger;
    private readonly Action<Action> _scheduleCleanup;

    private ViewModel? _current;
    private bool _guardActive;
    private bool _bypass;
    private Func<bool>? _request;

    // Mirrors the WPF-UI journal: one entry per page that was left and can be returned to, with the parameter that
    // page was opened with. The journal re-creates a transient page from its type alone, so without this the page
    // would come back without its id.
    // The depth is capped so old parameters are not kept alive for the whole session. The journal of WPF-UI is not
    // capped the same way, so the two may drift apart harmlessly: only the top entries matter for a back navigation.
    private const int MaxHistoryDepth = 50;

    private readonly LinkedList<PageEntry> _history = new();
    private PageEntry _currentEntry;
    private bool _hasCurrentEntry;
    private PageEntry? _returningTo;
    private object? _pendingParameter;

    /// <summary>Creates the navigator.</summary>
    /// <param name="navigation">The WPF-UI navigation service that performs the navigation.</param>
    /// <param name="logger">Logs guard failures; never with page content.</param>
    public PageNavigator(INavigationService navigation, ILogger<PageNavigator> logger)
        : this(navigation, logger, ScheduleOnUiIdle)
    {
    }

    /// <summary>Creates the navigator with its own scheduler for the deferred parameter cleanup, for tests.</summary>
    /// <param name="navigation">The WPF-UI navigation service that performs the navigation.</param>
    /// <param name="logger">Logs guard failures.</param>
    /// <param name="scheduleCleanup">Runs the given action once the navigation callbacks have finished.</param>
    internal PageNavigator(INavigationService navigation, ILogger<PageNavigator> logger, Action<Action> scheduleCleanup)
    {
        _navigation = navigation;
        _logger = logger;
        _scheduleCleanup = scheduleCleanup;
    }

    /// <summary>
    /// Navigates to <typeparamref name="TPage"/> keeping the back stack, passing <paramref name="parameter"/> to
    /// the page's view model. The pages set their own <c>DataContext</c>, so the data-context overload of
    /// <c>Navigate</c> cannot carry the value.
    /// </summary>
    /// <typeparam name="TPage">A page that implements <see cref="INavigableView{T}"/>.</typeparam>
    /// <param name="parameter">The value for the view model, or <see langword="null"/> for none.</param>
    /// <returns>
    /// <see langword="true"/> when the navigation happened. It is <see langword="false"/> when the page being left
    /// vetoed it; if the user then confirms, the navigation is issued again by itself.
    /// </returns>
    public bool NavigateWithHierarchy<TPage>(object? parameter = null) =>
        Open<TPage>(parameter, _navigation.NavigateWithHierarchy);

    /// <summary>
    /// Like <see cref="NavigateWithHierarchy{TPage}(object?)"/>, but for a page that has its own sidebar entry: it is
    /// opened as the entry opens it, so back navigation still returns to the page left. Opening such a page with the
    /// hierarchy would leave both entries highlighted, because WPF-UI then marks both as active.
    /// </summary>
    /// <typeparam name="TPage">A sidebar page that implements <see cref="INavigableView{T}"/>.</typeparam>
    /// <param name="parameter">The value for the view model, or <see langword="null"/> for none.</param>
    /// <returns>As for <see cref="NavigateWithHierarchy{TPage}(object?)"/>.</returns>
    public bool Navigate<TPage>(object? parameter = null) => Open<TPage>(parameter, _navigation.Navigate);

    private bool Open<TPage>(object? parameter, Func<Type, bool> open)
    {
        var viewModelType = typeof(TPage).GetInterfaces()
            .First(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(INavigableView<>))
            .GetGenericArguments()[0];

        var version = NavigationParameters.Set(viewModelType, parameter);

        // Lets the guard re-issue exactly this call, parameter included, once the user confirms leaving.
        _request = () => Open<TPage>(parameter, open);
        _pendingParameter = parameter;
        try
        {
            var navigated = open(typeof(TPage));
            if (navigated)
            {
                // The view model normally takes the value itself; this drops it if it never got to.
                _scheduleCleanup(() => NavigationParameters.Discard(viewModelType, version));
            }
            else
            {
                NavigationParameters.Discard(viewModelType, version);
            }

            return navigated;
        }
        catch
        {
            NavigationParameters.Discard(viewModelType, version);
            throw;
        }
        finally
        {
            _request = null;
            _pendingParameter = null;
        }
    }

    /// <summary>
    /// Navigates back through <paramref name="goBack"/> and makes the page that is returned to receive the
    /// parameter it was opened with, in <see cref="ViewModel.OnNavigatedToAsync(object?)"/>. Every back navigation of
    /// the shell goes through here, whoever starts it (back button, Alt+Left, a view model's <c>GoBack</c>).
    /// </summary>
    /// <param name="goBack">The navigation control's own back navigation; returns whether it navigated.</param>
    /// <returns>Whether the navigation went back.</returns>
    internal bool GoBack(Func<bool> goBack)
    {
        if (_history.Count == 0)
        {
            return goBack();
        }

        // Assumes a refused back navigation returns false synchronously, so the popped entry can be pushed back, and
        // that no navigation starts from a Navigated handler, so the single _returningTo and _pendingParameter
        // fields are never overwritten while one navigation is still running.
        var entry = _history.Last!.Value;
        _history.RemoveLast();
        var version = entry.ViewModelType is { } type ? NavigationParameters.Set(type, entry.Parameter) : 0;
        _returningTo = entry;
        var navigated = false;
        try
        {
            navigated = goBack();
        }
        finally
        {
            _returningTo = null;
            if (!navigated)
            {
                PushHistory(entry);
            }

            if (entry.ViewModelType is { } viewModelType)
            {
                if (navigated)
                {
                    _scheduleCleanup(() => NavigationParameters.Discard(viewModelType, version));
                }
                else
                {
                    NavigationParameters.Discard(viewModelType, version);
                }
            }
        }

        return navigated;
    }

    /// <summary>
    /// Asks the current page whether it may be left, for an action that leaves it without a navigation, such as
    /// restarting the app to install an update. It is the same check as for sidebar and back navigation.
    /// </summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns>
    /// <see langword="true"/> when there is no current page or it allows leaving; <see langword="false"/> when it
    /// refuses, when its check fails, or when a leave prompt is already open.
    /// </returns>
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the page's check throws, the safe outcome is to stay on the page.")]
    public async Task<bool> ConfirmLeaveAsync(CancellationToken cancellationToken = default)
    {
        if (_current is not { } current)
        {
            return true;
        }

        if (_guardActive)
        {
            return false;
        }

        // Navigation clicks while this prompt is open are swallowed, as in the navigation guard.
        _guardActive = true;
        try
        {
            return CommitPendingInput(current) && await current.CanLeaveAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            LogGuardFailed(ex);
            return false;
        }
        finally
        {
            _guardActive = false;
        }
    }

    /// <summary>
    /// Whether the user already agreed to end the app, so the window must close without asking again. Set by
    /// <see cref="ConfirmExitAsync"/>.
    /// </summary>
    internal bool ExitConfirmed { get; private set; }

    /// <summary>
    /// Asks the current page whether the app may end, like <see cref="ConfirmLeaveAsync"/>, and remembers an
    /// agreement in <see cref="ExitConfirmed"/> so that the window's closing check and the "Restart now" path do not
    /// both prompt.
    /// </summary>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <returns><see langword="true"/> when the app may end.</returns>
    public async Task<bool> ConfirmExitAsync(CancellationToken cancellationToken = default)
    {
        if (ExitConfirmed)
        {
            return true;
        }

        ExitConfirmed = await ConfirmLeaveAsync(cancellationToken);

        return ExitConfirmed;
    }

    /// <summary>
    /// Finds the view model of a shown page. The pages set their own <c>DataContext</c> to themselves, so the data
    /// context is the page and not the view model; the view model comes from <see cref="INavigableView{T}"/>
    /// instead. A page without it, such as the home page, falls back to a view model in its data context.
    /// </summary>
    /// <param name="page">The page the navigation control shows.</param>
    /// <returns>The page's view model, or <see langword="null"/> if it has none.</returns>
    internal static ViewModel? ViewModelOf(object? page)
    {
        // INavigableView<out T> is covariant, so any page with a view model matches INavigableView<object>.
        if (page is INavigableView<object> { ViewModel: ViewModel viewModel })
        {
            return viewModel;
        }

        return page is FrameworkElement { DataContext: ViewModel dataContext } ? dataContext : null;
    }

    /// <summary>
    /// Called by the shell once a page is shown. Resolves the page's view model with <see cref="ViewModelOf"/>
    /// rather than from its data context, which is the page itself, so the leave guard and the back history see the
    /// real view model.
    /// </summary>
    /// <param name="page">The page the navigation control now shows.</param>
    internal void OnNavigated(object? page) => SetCurrent(ViewModelOf(page));

    /// <summary>Records the view model of the page that is now shown, or <see langword="null"/> if it has none.</summary>
    /// <param name="viewModel">The view model of the current page.</param>
    internal void SetCurrent(ViewModel? viewModel)
    {
        _current = viewModel;

        // Arriving by a back navigation consumes the entry GoBack already popped; any other arrival leaves the page
        // that was shown before as the one to return to.
        if (_hasCurrentEntry && _returningTo is null)
        {
            PushHistory(_currentEntry);
        }

        var parameter = _returningTo is { } returning
            ? returning.Parameter
            : _pendingParameter;
        _currentEntry = new PageEntry(viewModel?.GetType(), parameter);
        _hasCurrentEntry = true;
    }

    private void PushHistory(PageEntry entry)
    {
        _history.AddLast(entry);
        if (_history.Count > MaxHistoryDepth)
        {
            _history.RemoveFirst();
        }
    }

    private readonly record struct PageEntry(Type? ViewModelType, object? Parameter);

    /// <summary>
    /// Called by the shell while a navigation is starting. Returns whether the shell must cancel it. When the
    /// current page needs to ask the user first, it cancels, and re-issues the navigation if the user agrees.
    /// </summary>
    /// <param name="fallbackReissue">
    /// Re-issues the navigation when it did not come from <see cref="NavigateWithHierarchy{TPage}(object?)"/> or
    /// <see cref="Navigate{TPage}(object?)"/>
    /// (for example a sidebar click); returns whether it navigated.
    /// </param>
    /// <returns><see langword="true"/> when the navigation must be cancelled.</returns>
    internal bool ShouldCancelNavigating(Func<bool> fallbackReissue) => Guard(_request ?? fallbackReissue);

    /// <summary>
    /// Called by the shell when the back button is clicked. Returns whether the shell must skip its own back
    /// navigation because the guard handles it.
    /// </summary>
    /// <param name="goBack">
    /// Navigates back; called once the user agrees to leave, also when the page allows it at once, so the page is
    /// asked exactly once.
    /// </param>
    /// <returns><see langword="true"/> when the normal back navigation must not run.</returns>
    internal bool TryGuardBack(Func<bool> goBack) => Guard(goBack, runWhenAllowed: true);

    /// <summary>Runs the page's pending-input commit; false when the input could not be committed.</summary>
    private static bool CommitPendingInput(ViewModel page) => page.CommitPendingInput?.Invoke() ?? true;

    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the page's check throws, the safe outcome is to stay on the page.")]
    private bool Guard(Func<bool> reissue, bool runWhenAllowed = false)
    {
        if (_bypass || _current is not { } current)
        {
            return false;
        }

        // A second click while the prompt is open is swallowed.
        if (_guardActive)
        {
            return true;
        }

        Task<bool> pending;
        try
        {
            if (!CommitPendingInput(current))
            {
                return true;
            }

            pending = current.CanLeaveAsync();
        }
        catch (Exception ex)
        {
            // A check that throws before returning a task keeps the user on the page.
            LogGuardFailed(ex);
            return true;
        }

        if (pending.IsCompletedSuccessfully)
        {
            if (!pending.Result)
            {
                return true;
            }

            if (!runWhenAllowed)
            {
                return false;
            }

            RunBypassed(reissue);
            return true;
        }

        _guardActive = true;
        _ = RunGuardAsync(pending, current, reissue);

        return true;
    }

    [SuppressMessage("Usage", "VSTHRD003:Avoid awaiting foreign Tasks", Justification = "The task comes from the view model's own CanLeaveAsync and is awaited on the UI thread without blocking.")]
    [SuppressMessage("Design", "CA1031:Do not catch general exception types", Justification = "Whatever the page's check throws, the safe outcome is to stay on the page.")]
    private async Task RunGuardAsync(Task<bool> pending, ViewModel guarded, Func<bool> reissue)
    {
        var mayLeave = false;
        try
        {
            mayLeave = await pending;
        }
        catch (Exception ex)
        {
            // Staying on the page is the safe outcome.
            LogGuardFailed(ex);
        }
        finally
        {
            _guardActive = false;
        }

        if (!mayLeave || !ReferenceEquals(_current, guarded))
        {
            return;
        }

        RunBypassed(reissue);
    }

    /// <summary>Runs the navigation without the guard asking again.</summary>
    private void RunBypassed(Func<bool> reissue)
    {
        _bypass = true;
        try
        {
            _ = reissue();
        }
        finally
        {
            _bypass = false;
        }
    }

    [SuppressMessage("Usage", "VSTHRD001:Avoid legacy thread switching APIs", Justification = "Only defers a cleanup until the navigation callbacks finished; no thread switch is awaited.")]
    private static void ScheduleOnUiIdle(Action action)
    {
        if (Application.Current?.Dispatcher is { } dispatcher)
        {
            _ = dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, action);
        }
        else
        {
            action();
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Checking whether the page may be left failed; staying on the page.")]
    private partial void LogGuardFailed(Exception exception);
}

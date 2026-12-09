using Wpf.Ui.Abstractions.Controls;

namespace NexGrades.App.Features.Onboarding;

/// <summary>
/// Interaction logic for OnboardingPage.xaml
/// </summary>
public partial class OnboardingPage : INavigableView<OnboardingViewModel>
{
    /// <summary>Creates the page, which the navigation service resolves from DI together with its view model.</summary>
    /// <param name="vm">The view model that drives this page.</param>
    public OnboardingPage(OnboardingViewModel vm)
    {
        ViewModel = vm;
        DataContext = this;

        InitializeComponent();
    }

    /// <summary>The view model that drives this page.</summary>
    public OnboardingViewModel ViewModel { get; }
}

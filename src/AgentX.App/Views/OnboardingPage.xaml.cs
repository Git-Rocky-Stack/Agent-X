using AgentX.App.Controls;
using AgentX.App.Helpers;
using AgentX.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AgentX.App.Views;

public sealed partial class OnboardingPage : Page
{
    public OnboardingViewModel ViewModel { get; }

    public OnboardingPage()
    {
        ViewModel = PageViewModelFactory.Create<OnboardingViewModel>();
        InitializeComponent();
        Loaded += async (_, _) => await ViewModel.InitializeAsync();
        ViewModel.PropertyChanged += (_, e) =>
        {
            // A new step starts at its title, wherever the last one was scrolled to.
            if (e.PropertyName == nameof(ViewModel.CurrentStep))
            {
                PageScroller.ChangeView(null, 0, null, disableAnimation: true);
            }
        };
    }

    public static Visibility ShownOn(int current, int step) =>
        current == step ? Visibility.Visible : Visibility.Collapsed;

    public static LampState StepLamp(int current, int step) =>
        step == current ? LampState.Scope : step < current ? LampState.Go : LampState.Off;
}

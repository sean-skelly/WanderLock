using System.Diagnostics.CodeAnalysis;
using System.Windows;

namespace WanderLock.Wpf.View;

/// <summary>
/// The Set Password… dialog, shown by the elevated copy of the app. The password goes straight from the <c>PasswordBox</c> to
/// <see cref="SetPasswordViewModel.Save"/>; it is never bound or kept. Remove Password shows while one is stored.
/// </summary>
[ExcludeFromCodeCoverage(Justification = "A WPF dialog: hands the PasswordBox text to SetPasswordViewModel, which is tested")]
public partial class SetPasswordWindow : Window
{
    private readonly SetPasswordViewModel _viewModel;

    public SetPasswordWindow(SetPasswordViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = viewModel;
        RemoveButton.Visibility = viewModel.CanRemove ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) =>
        {
            Activate(); // the elevated copy starts behind the user's windows
            PasswordInput.Focus();
        };
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Save(PasswordInput.Password))
            Finish();
        else
            ShowError();
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Remove())
            Finish();
        else
            ShowError();
    }

    private void Finish()
    {
        PasswordInput.Clear();
        DialogResult = true;
    }

    private void ShowError()
    {
        ErrorText.Text = _viewModel.Error;
        ErrorText.Visibility = Visibility.Visible;
        PasswordInput.Focus();
    }
}

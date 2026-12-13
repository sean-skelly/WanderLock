using System.Windows;
using BLEUnlockWin.ViewModel;

namespace BLEUnlockWin;

/// <summary>
/// The Set Password… dialog. The password goes straight from the <c>PasswordBox</c> to
/// <see cref="SetPasswordViewModel.Save"/>; it is never bound or kept.
/// </summary>
public partial class SetPasswordWindow : Window
{
    private readonly SetPasswordViewModel _viewModel;

    public SetPasswordWindow(SetPasswordViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = viewModel;
        Loaded += (_, _) => PasswordInput.Focus();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_viewModel.Save(PasswordInput.Password))
        {
            PasswordInput.Clear();
            DialogResult = true;
            return;
        }

        ErrorText.Text = _viewModel.Error;
        ErrorText.Visibility = Visibility.Visible;
        PasswordInput.Focus();
    }
}

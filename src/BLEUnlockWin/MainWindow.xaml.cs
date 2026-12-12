using BLEUnlockWin.ViewModel;
using System.Windows;

namespace BLEUnlockWin;

/// <summary>
/// Interaction logic for MainWindow.xaml. All state and actions live in the view models;
/// this class only wires up the DataContexts: <see cref="DeviceViewModel"/> for the window,
/// <see cref="AutomationViewModel"/> for the automation panel.
/// </summary>
public partial class MainWindow : Window
{
    private readonly DeviceViewModel _deviceViewModel;

    public MainWindow(DeviceViewModel deviceViewModel, AutomationViewModel automationViewModel)
    {
        InitializeComponent();

        _deviceViewModel = deviceViewModel ?? throw new ArgumentNullException(nameof(deviceViewModel));
        DataContext = _deviceViewModel;
        AutomationPanel.DataContext = automationViewModel ?? throw new ArgumentNullException(nameof(automationViewModel));

        Loaded += OnLoaded;
    }

    /// <summary>
    /// The status window only hides when closed; the app keeps running in the tray until Quit.
    /// </summary>
    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (!App.IsQuitting)
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    /// <summary>
    /// Populate the device list as soon as the window opens
    /// </summary>
    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        if (_deviceViewModel.ScanForDevicesCommand.CanExecute(null))
            _deviceViewModel.ScanForDevicesCommand.Execute(null);
    }
}

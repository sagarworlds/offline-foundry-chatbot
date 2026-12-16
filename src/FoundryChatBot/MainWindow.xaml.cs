using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using FoundryChatBot.ViewModels;
using FoundryChatBot.Views;

namespace FoundryChatBot;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;
    private readonly ISqliteHistoryService _sqliteHistoryService;
    private double _lastHistoryWidth = 380;

    public MainWindow()
    {
        InitializeComponent();

        _sqliteHistoryService = new SqliteHistoryService();
        var settingsService = new SettingsService();
        var localSdkService = new FoundryLocalService();
        var restService = new FoundryRestService();
        var demoService = new FoundryDemoService();

        _viewModel = new MainViewModel(
            _sqliteHistoryService,
            settingsService,
            localSdkService,
            restService,
            demoService);

        DataContext = _viewModel;

        _viewModel.RequestScrollToBottom += OnRequestScrollToBottom;
        _viewModel.RequestOpenSettingsDialog += ShowSettingsDialogAsync;
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        StateChanged += MainWindow_StateChanged;

        Loaded += async (s, e) =>
        {
            await _viewModel.InitializeAsync();
            TxtInput.Focus();
        };
    }

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        bool isMaximized = WindowState == WindowState.Maximized;
        RootLayoutGrid.Margin = isMaximized ? new Thickness(7) : new Thickness(0);
        string iconKey = isMaximized ? "IconRestore" : "IconMaximize";
        if (TryFindResource(iconKey) is Geometry geom)
        {
            MaximizeRestoreIcon.Data = geom;
        }
    }

    private void ViewModel_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsSidebarOpen))
        {
            UpdateSidebarState(_viewModel.IsSidebarOpen);
        }
    }

    private void UpdateSidebarState(bool isOpen)
    {
        if (!isOpen)
        {
            if (ColHistory.ActualWidth > 50)
            {
                _lastHistoryWidth = ColHistory.ActualWidth;
            }
            ColHistory.Width = new GridLength(0);
            ColSplitter.Width = new GridLength(0);
        }
        else
        {
            double restoreWidth = _lastHistoryWidth > 200 ? _lastHistoryWidth : 380;
            ColHistory.Width = new GridLength(restoreWidth);
            ColSplitter.Width = new GridLength(8);
        }
    }

    private void GridSplitter_DragCompleted(object sender, DragCompletedEventArgs e)
    {
        if (ColHistory.ActualWidth < 40 && _viewModel.IsSidebarOpen)
        {
            _viewModel.IsSidebarOpen = false;
        }
    }

    private void MessageTextBox_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (!e.Handled && ChatScrollViewer != null)
        {
            e.Handled = true;
            var eventArg = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = sender
            };
            ChatScrollViewer.RaiseEvent(eventArg);
        }
    }

    private void OnRequestScrollToBottom()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            ChatScrollViewer?.ScrollToEnd();
        });
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _viewModel.StopGenerationCommand.CanExecute(null))
        {
            _viewModel.StopGenerationCommand.Execute(null);
            e.Handled = true;
        }
        else if (e.Key == Key.N && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            if (_viewModel.NewSessionCommand.CanExecute(null))
            {
                _viewModel.NewSessionCommand.Execute(null);
                e.Handled = true;
            }
        }
    }

    private void TxtInput_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                // Shift+Enter -> Insert new line
                int caretIndex = TxtInput.CaretIndex;
                TxtInput.Text = TxtInput.Text.Insert(caretIndex, Environment.NewLine);
                TxtInput.CaretIndex = caretIndex + Environment.NewLine.Length;
                e.Handled = true;
            }
            else
            {
                // Enter -> Send message
                e.Handled = true;
                if (_viewModel.SendMessageCommand.CanExecute(null))
                {
                    _viewModel.SendMessageCommand.Execute(null);
                }
            }
        }
    }

    private async void BtnOpenSettings_Click(object sender, RoutedEventArgs e)
    {
        await _viewModel.OpenSettingsAsync();
    }

    private void BtnMinimize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void BtnMaximize_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void BtnClose_Click(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private Task<SettingsDialogResult?> ShowSettingsDialogAsync(FoundrySettings currentSettings)
    {
        var dialog = new SettingsDialog(
            currentSettings,
            _sqliteHistoryService,
            mode => _viewModel.GetActiveAiService(mode))
        {
            Owner = this
        };

        bool? result = dialog.ShowDialog();
        if (result == true)
        {
            return Task.FromResult<SettingsDialogResult?>(
                new SettingsDialogResult(dialog.ResultSettings, dialog.HistoryCleared));
        }

        if (dialog.HistoryCleared)
        {
            return Task.FromResult<SettingsDialogResult?>(
                new SettingsDialogResult(null, true));
        }

        return Task.FromResult<SettingsDialogResult?>(null);
    }
}
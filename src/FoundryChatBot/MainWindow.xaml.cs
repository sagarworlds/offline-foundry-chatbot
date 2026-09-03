using System;
using System.ComponentModel;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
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
    private double _lastHistoryWidth = 440;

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

        Loaded += async (s, e) =>
        {
            await _viewModel.InitializeAsync();
            TxtInput.Focus();
        };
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
            double restoreWidth = _lastHistoryWidth > 200 ? _lastHistoryWidth : 440;
            ColHistory.Width = new GridLength(restoreWidth);
            ColSplitter.Width = new GridLength(8);
        }
    }

    private void OnRequestScrollToBottom()
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            ChatScrollViewer?.ScrollToEnd();
        });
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

    private Task<FoundrySettings?> ShowSettingsDialogAsync(FoundrySettings currentSettings)
    {
        var dialog = new SettingsDialog(currentSettings, _sqliteHistoryService)
        {
            Owner = this
        };

        bool? result = dialog.ShowDialog();
        if (result == true)
        {
            return Task.FromResult<FoundrySettings?>(dialog.ResultSettings);
        }

        return Task.FromResult<FoundrySettings?>(null);
    }
}
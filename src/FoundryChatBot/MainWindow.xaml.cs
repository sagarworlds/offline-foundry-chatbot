using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using FoundryChatBot.ViewModels;
using FoundryChatBot.Views;
using Microsoft.Win32;

namespace FoundryChatBot;

public partial class MainWindow : Window
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 0x00000002;
    private const double MaxSidebarWidthCap = 600;
    private const double MinChatAreaWidth = 360;
    private const double SplitterWidth = 8;

    private readonly MainViewModel _viewModel;
    private readonly ISqliteHistoryService _sqliteHistoryService;
    private readonly SettingsService _settingsService;
    private readonly FoundryLocalService _localSdkService;
    private readonly FoundryRestService _restService;
    private HwndSource? _hwndSource;
    private double _lastHistoryWidth = 380;

    public MainWindow()
    {
        InitializeComponent();

        _sqliteHistoryService = new SqliteHistoryService();
        _settingsService = new SettingsService();
        _localSdkService = new FoundryLocalService();
        _restService = new FoundryRestService();
        var demoService = new FoundryDemoService();

        _viewModel = new MainViewModel(
            _sqliteHistoryService,
            _settingsService,
            _localSdkService,
            _restService,
            demoService);

        DataContext = _viewModel;

        _viewModel.RequestScrollToBottom += OnRequestScrollToBottom;
        _viewModel.RequestOpenSettingsDialog += ShowSettingsDialogAsync;
        _viewModel.RequestRenameSessionDialog += ShowRenameSessionDialogAsync;
        _viewModel.RequestExportMarkdownDialog += ShowExportMarkdownDialogAsync;
        _viewModel.PropertyChanged += ViewModel_PropertyChanged;
        StateChanged += MainWindow_StateChanged;

        Loaded += async (s, e) =>
        {
            await _viewModel.InitializeAsync();
            TxtInput.Focus();
        };
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        _hwndSource = HwndSource.FromHwnd(handle);
        _hwndSource?.AddHook(WndProc);
    }

    protected override void OnClosed(EventArgs e)
    {
        _hwndSource?.RemoveHook(WndProc);
        _hwndSource = null;

        (_sqliteHistoryService as IDisposable)?.Dispose();
        _localSdkService.Dispose();
        _settingsService.Dispose();

        base.OnClosed(e);
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmGetMinMaxInfo)
        {
            WmGetMinMaxInfoHandler(hwnd, lParam);
            handled = true;
        }
        return IntPtr.Zero;
    }

    private static void WmGetMinMaxInfoHandler(IntPtr hwnd, IntPtr lParam)
    {
        var mmi = Marshal.PtrToStructure<MINMAXINFO>(lParam);
        IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor != IntPtr.Zero)
        {
            var monitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (GetMonitorInfo(monitor, ref monitorInfo))
            {
                RECT rcWorkArea = monitorInfo.rcWork;
                RECT rcMonitorArea = monitorInfo.rcMonitor;
                mmi.ptMaxPosition.x = rcWorkArea.Left - rcMonitorArea.Left;
                mmi.ptMaxPosition.y = rcWorkArea.Top - rcMonitorArea.Top;
                mmi.ptMaxSize.x = rcWorkArea.Right - rcWorkArea.Left;
                mmi.ptMaxSize.y = rcWorkArea.Bottom - rcWorkArea.Top;
            }
        }
        Marshal.StructureToPtr(mmi, lParam, true);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MINMAXINFO
    {
        public POINT ptReserved;
        public POINT ptMaxSize;
        public POINT ptMaxPosition;
        public POINT ptMinTrackSize;
        public POINT ptMaxTrackSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    private void MainWindow_StateChanged(object? sender, EventArgs e)
    {
        bool isMaximized = WindowState == WindowState.Maximized;
        RootLayoutGrid.Margin = new Thickness(0);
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

    private double GetMaxAllowedHistoryWidth()
    {
        if (ContentLayoutGrid == null || ContentLayoutGrid.ActualWidth <= 0)
            return MaxSidebarWidthCap;

        return Math.Min(MaxSidebarWidthCap, Math.Max(0, ContentLayoutGrid.ActualWidth - SplitterWidth - MinChatAreaWidth));
    }

    private void ContentLayoutGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double maxAllowed = GetMaxAllowedHistoryWidth();
        ColHistory.MaxWidth = maxAllowed;
        if (_viewModel.IsSidebarOpen && ColHistory.Width.IsAbsolute && ColHistory.Width.Value > maxAllowed)
        {
            ColHistory.Width = new GridLength(maxAllowed);
            _lastHistoryWidth = maxAllowed;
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
            double maxAllowed = GetMaxAllowedHistoryWidth();
            ColHistory.MaxWidth = maxAllowed;
            double restoreWidth = _lastHistoryWidth > 200 ? _lastHistoryWidth : 380;
            restoreWidth = Math.Min(restoreWidth, maxAllowed);
            ColHistory.Width = new GridLength(restoreWidth);
            ColSplitter.Width = new GridLength(SplitterWidth);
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
                // Shift+Enter -> Insert newline while preserving SelectedText replacement and undo stack
                EditingCommands.EnterLineBreak.Execute(null, TxtInput);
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
            mode => _viewModel.GetActiveAiService(mode),
            _localSdkService,
            _restService)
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

    private Task<string?> ShowRenameSessionDialogAsync(ConversationSession session)
    {
        var dialog = new RenameSessionDialog(session.Title)
        {
            Owner = this
        };

        return Task.FromResult(dialog.ShowDialog() == true ? dialog.NewTitle : null);
    }

    private async Task<string?> ShowExportMarkdownDialogAsync(string defaultFileName, string markdownContent)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Export Conversation to Markdown",
            FileName = defaultFileName,
            DefaultExt = ".md",
            Filter = "Markdown files (*.md)|*.md|Text files (*.txt)|*.txt|All files (*.*)|*.*"
        };

        if (dialog.ShowDialog(this) != true)
            return null;

        await File.WriteAllTextAsync(dialog.FileName, markdownContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        return dialog.FileName;
    }
}
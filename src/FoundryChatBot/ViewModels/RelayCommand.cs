using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;

namespace FoundryChatBot.ViewModels;

public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
    }

    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), canExecute != null ? _ => canExecute() : null)
    {
    }

    public bool CanExecute(object? parameter) => _canExecute == null || _canExecute(parameter);

    public void Execute(object? parameter) => _execute(parameter);

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public void RaiseCanExecuteChanged() => InvalidateRequerySuggested();

    internal static void InvalidateRequerySuggested()
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher != null && !dispatcher.CheckAccess() && !dispatcher.HasShutdownStarted)
        {
            dispatcher.BeginInvoke(CommandManager.InvalidateRequerySuggested);
        }
        else
        {
            CommandManager.InvalidateRequerySuggested();
        }
    }
}

public class AsyncRelayCommand : ICommand
{
    private readonly Func<object?, Task> _execute;
    private readonly Predicate<object?>? _canExecute;
    private readonly Action<Exception>? _onError;
    private readonly bool _allowConcurrent;
    private readonly object _syncLock = new();
    private volatile bool _isExecuting;

    public AsyncRelayCommand(
        Func<object?, Task> execute,
        Predicate<object?>? canExecute = null,
        Action<Exception>? onError = null,
        bool allowConcurrent = false)
    {
        _execute = execute ?? throw new ArgumentNullException(nameof(execute));
        _canExecute = canExecute;
        _onError = onError;
        _allowConcurrent = allowConcurrent;
    }

    public AsyncRelayCommand(
        Func<Task> execute,
        Func<bool>? canExecute = null,
        Action<Exception>? onError = null,
        bool allowConcurrent = false)
        : this(_ => execute(), canExecute != null ? _ => canExecute() : null, onError, allowConcurrent)
    {
    }

    public bool CanExecute(object? parameter)
    {
        if (!_allowConcurrent && _isExecuting)
            return false;

        return _canExecute == null || _canExecute(parameter);
    }

    public async void Execute(object? parameter)
    {
        await ExecuteAsync(parameter);
    }

    public async Task ExecuteAsync(object? parameter)
    {
        if (!CanExecute(parameter))
            return;

        if (!_allowConcurrent)
        {
            lock (_syncLock)
            {
                if (_isExecuting)
                    return;

                _isExecuting = true;
            }
            RaiseCanExecuteChanged();
        }

        try
        {
            await _execute(parameter);
        }
        catch (Exception ex)
        {
            if (_onError != null)
            {
                _onError(ex);
            }
            else
            {
                Trace.TraceError($"Unhandled exception in AsyncRelayCommand: {ex}");
                throw;
            }
        }
        finally
        {
            if (!_allowConcurrent)
            {
                lock (_syncLock)
                {
                    _isExecuting = false;
                }
            }
            RaiseCanExecuteChanged();
        }
    }

    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    public void RaiseCanExecuteChanged() => RelayCommand.InvalidateRequerySuggested();
}

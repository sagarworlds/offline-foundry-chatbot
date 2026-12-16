using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using FoundryChatBot.Converters;
using FoundryChatBot.Models;
using FoundryChatBot.Services;
using FoundryChatBot.ViewModels;
using Xunit;

namespace FoundryChatBot.Tests;

public class AdditionalServicesAndUiTests
{
    [Fact]
    public async Task FoundryDemoService_PreCancelledToken_ThrowsOperationCanceledException()
    {
        var service = new FoundryDemoService();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in service.StreamResponseAsync([], "hello", new FoundrySettings(), cts.Token))
            {
            }
        });
    }

    [Fact]
    public async Task FoundryDemoService_StreamsResponseAndTestsConnection()
    {
        var service = new FoundryDemoService();
        Assert.True(await service.TestConnectionAsync(new FoundrySettings()));

        var sb = new StringBuilder();
        await foreach (var token in service.StreamResponseAsync([], "hello", new FoundrySettings()))
        {
            sb.Append(token);
        }

        Assert.Contains("Foundry AI Assistant", sb.ToString());
    }

    [Fact]
    public void Converters_WorkCorrectlyForWhitespaceBoolAndRole()
    {
        var strConv = new StringNullOrEmptyToVisibilityConverter();
        Assert.Equal(Visibility.Visible, strConv.Convert("", typeof(Visibility), null!, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, strConv.Convert(" ", typeof(Visibility), null!, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, strConv.Convert("hi", typeof(Visibility), null!, CultureInfo.InvariantCulture));

        var invStrConv = new StringNullOrEmptyToVisibilityConverter { Invert = true };
        Assert.Equal(Visibility.Collapsed, invStrConv.Convert("", typeof(Visibility), null!, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Visible, invStrConv.Convert("Copied!", typeof(Visibility), null!, CultureInfo.InvariantCulture));

        var boolConv = new BoolToVisibilityConverter();
        Assert.Equal(Visibility.Visible, boolConv.Convert(true, typeof(Visibility), null!, CultureInfo.InvariantCulture));
        Assert.Equal(Visibility.Collapsed, boolConv.Convert(false, typeof(Visibility), null!, CultureInfo.InvariantCulture));

        var roleConv = new RoleToHorizontalAlignmentConverter();
        Assert.Equal(HorizontalAlignment.Right, roleConv.Convert(MessageRole.User, typeof(HorizontalAlignment), null!, CultureInfo.InvariantCulture));
        Assert.Equal(HorizontalAlignment.Left, roleConv.Convert(MessageRole.Assistant, typeof(HorizontalAlignment), null!, CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task AsyncRelayCommand_PreventsConcurrentReentrancyAndInvokesErrorHandler()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int executions = 0;

        var cmd = new AsyncRelayCommand(async () =>
        {
            Interlocked.Increment(ref executions);
            started.TrySetResult();
            await release.Task;
        });

        var firstRun = cmd.ExecuteAsync(null);
        await started.Task;
        Assert.False(cmd.CanExecute(null));

        await cmd.ExecuteAsync(null);
        Assert.Equal(1, executions);

        release.SetResult();
        await firstRun;
        Assert.True(cmd.CanExecute(null));

        Exception? captured = null;
        var errorCmd = new AsyncRelayCommand(
            () => Task.FromException(new InvalidOperationException("Boom")),
            onError: ex => captured = ex);

        await errorCmd.ExecuteAsync(null);
        Assert.IsType<InvalidOperationException>(captured);
    }

    [Fact]
    public async Task FoundryLocalService_DisposeThrowsOnSubsequentUse()
    {
        var service = new FoundryLocalService();
        service.Dispose();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => service.TestConnectionAsync(new FoundrySettings()));
    }
}

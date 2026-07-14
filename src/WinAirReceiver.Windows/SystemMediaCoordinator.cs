// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Control;
using WinAirReceiver.Playback;

namespace WinAirReceiver.Windows;

internal sealed class SystemMediaCoordinator : IDisposable
{
    private readonly ISystemMediaController controller;
    private readonly Func<DacpRemoteCommand, Task<bool>> sendRemoteCommandAsync;
    private readonly NativeIntegrationEventLogger? eventLogger;
    private bool disposed;

    public SystemMediaCoordinator(
        ISystemMediaController controller,
        Func<DacpRemoteCommand, Task<bool>> sendRemoteCommandAsync,
        NativeIntegrationEventLogger? eventLogger = null)
    {
        this.controller = controller;
        this.sendRemoteCommandAsync = sendRemoteCommandAsync;
        this.eventLogger = eventLogger;
        controller.CommandRequested += ControllerCommandRequested;
    }

    public void Refresh(ReceiverHostState hostState, NowPlayingState nowPlaying)
    {
        if (disposed)
        {
            return;
        }

        var playbackState = SystemMediaProjection.CreatePlaybackState(hostState, nowPlaying);
        if (playbackState == SystemMediaPlaybackState.Closed)
        {
            controller.Clear();
            return;
        }

        controller.UpdateNowPlaying(
            SystemMediaProjection.CreateDisplay(nowPlaying),
            playbackState);
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        controller.CommandRequested -= ControllerCommandRequested;
        controller.Clear();
        if (controller is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }

    private void ControllerCommandRequested(object? sender, MediaTransportCommand command)
    {
        var dacpCommand = SystemMediaProjection.ToDacpCommand(command);
        eventLogger?.Invoke("information", "windows_smtc_command_received", new Dictionary<string, object?>
        {
            ["command"] = command.ToString(),
            ["dacpCommand"] = dacpCommand.ToString()
        });
        _ = Task.Run(async () =>
        {
            try
            {
                var succeeded = await sendRemoteCommandAsync(dacpCommand).ConfigureAwait(false);
                eventLogger?.Invoke(
                    succeeded ? "information" : "warning",
                    "windows_smtc_command_dispatched",
                    new Dictionary<string, object?>
                    {
                        ["command"] = command.ToString(),
                        ["dacpCommand"] = dacpCommand.ToString(),
                        ["succeeded"] = succeeded
                    });
            }
            catch (Exception ex)
            {
                eventLogger?.Invoke("warning", "windows_smtc_command_failed", new Dictionary<string, object?>
                {
                    ["command"] = command.ToString(),
                    ["dacpCommand"] = dacpCommand.ToString(),
                    ["exceptionType"] = ex.GetType().Name,
                    ["message"] = ex.Message
                });
            }
        });
    }
}

// SPDX-License-Identifier: GPL-3.0-or-later

using WinAirReceiver.Http;

namespace WinAirReceiver.Windows.FileReceive;

internal sealed class DisabledUploadHandler : IUploadHandler
{
    public static DisabledUploadHandler Instance { get; } = new();

    private DisabledUploadHandler()
    {
    }

    public Task<UploadOutcome> HandleUploadAsync(
        UploadRequest request,
        Stream content,
        CancellationToken cancellationToken)
    {
        return Task.FromResult(UploadOutcome.Rejected(UploadRejectCode.Busy, "File upload is turned off on this receiver."));
    }
}

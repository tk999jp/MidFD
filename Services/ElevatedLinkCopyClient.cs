using System.Diagnostics;
using System.IO.Pipes;
using MidFD.FileOperationHelperProtocol;

namespace MidFD.Services;

internal interface ILinkOperationCopyPort
{
    Task<ElevatedLinkCopyResponse> CopyAsync(
        IReadOnlyList<ElevatedLinkCopyItem> items,
        CancellationToken cancellationToken);
}

internal sealed class ElevatedLinkCopyClient : ILinkOperationCopyPort
{
    private const int ProtocolVersion = ElevatedLinkCopyProtocol.CurrentVersion;
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(20);

    public async Task<ElevatedLinkCopyResponse> CopyAsync(
        IReadOnlyList<ElevatedLinkCopyItem> items,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (items.Count == 0)
        {
            return new ElevatedLinkCopyResponse { ProtocolVersion = ProtocolVersion };
        }

        string helperPath = Path.Combine(AppContext.BaseDirectory, "MidFD.FileOperationHelper.exe");
        if (!File.Exists(helperPath))
        {
            throw new ElevatedLinkCopyRequestNotSentException("link operation helper is not bundled", new FileNotFoundException("link operation helper is not bundled", helperPath));
        }

        string operationId = Guid.NewGuid().ToString("N");
        string pipeName = $"MidFD.LinkCopy.{operationId}";
        using var pipe = new NamedPipeServerStream(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

        Process? helper = null;
        try
        {
            var startInfo = new ProcessStartInfo
            {
                FileName = helperPath,
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            };
            startInfo.ArgumentList.Add("--pipe");
            startInfo.ArgumentList.Add(pipeName);
            startInfo.ArgumentList.Add("--parent-pid");
            startInfo.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            startInfo.ArgumentList.Add("--operation-id");
            startInfo.ArgumentList.Add(operationId);
            startInfo.ArgumentList.Add("--protocol-version");
            startInfo.ArgumentList.Add(ProtocolVersion.ToString(System.Globalization.CultureInfo.InvariantCulture));
            try
            {
                helper = Process.Start(startInfo)
                    ?? throw new InvalidOperationException("link operation helper could not start");
            }
            catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                throw new ElevatedLinkCopyCanceledException();
            }
            catch (Exception ex)
            {
                throw new ElevatedLinkCopyRequestNotSentException("link operation helper could not start", ex);
            }

            using var communicationLifetime = new CancellationTokenSource(OperationTimeout);
            using (var connectLifetime = CancellationTokenSource.CreateLinkedTokenSource(
                       cancellationToken, communicationLifetime.Token))
            {
                try
                {
                    await pipe.WaitForConnectionAsync(connectLifetime.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    throw;
                }
                catch (OperationCanceledException ex) when (communicationLifetime.IsCancellationRequested)
                {
                    throw new ElevatedLinkCopyRequestNotSentException("link operation helper connection timeout", new TimeoutException("link operation helper connection timeout", ex));
                }
                catch (Exception ex)
                {
                    throw new ElevatedLinkCopyRequestNotSentException("link operation helper connection failed before request transmission", ex);
                }
            }

            var request = new ElevatedLinkCopyRequest
            {
                ProtocolVersion = ProtocolVersion,
                OperationId = operationId,
                ParentProcessId = Environment.ProcessId,
                Items = items.ToList()
            };
            ElevatedLinkCopyResponse response = await ExchangeOverPipeAsync(
                pipe, request, items, cancellationToken, communicationLifetime.Token).ConfigureAwait(false);
            ValidateResponse(response, items, operationId);

            if (!helper.WaitForExit(1_000))
            {
                response.ParentSideFailureMessage = "link operation helper did not exit after returning a valid response";
            }
            else if (helper.ExitCode != 0)
            {
                response.ParentSideFailureMessage = $"link operation helper exited with code {helper.ExitCode} after returning a valid response";
            }

            return response;
        }
        finally
        {
            if (helper != null)
            {
                try
                {
                    if (!helper.HasExited)
                    {
                        helper.WaitForExit(1_000);
                        if (!helper.HasExited) helper.Kill(entireProcessTree: true);
                    }
                }
                catch { }
                helper.Dispose();
            }
        }
    }

    internal static async Task<ElevatedLinkCopyResponse> ExchangeOverPipeAsync(
        Stream pipe,
        ElevatedLinkCopyRequest request,
        IReadOnlyList<ElevatedLinkCopyItem> items,
        CancellationToken userCancellationToken,
        CancellationToken communicationToken)
    {
        userCancellationToken.ThrowIfCancellationRequested();
        var stopRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration stopRegistration = userCancellationToken.Register(
            static state => ((TaskCompletionSource)state!).TrySetResult(), stopRequested);

        // Once writing starts, finish the complete frame even if the user requests a stop.
        userCancellationToken.ThrowIfCancellationRequested();
        try
        {
            await ElevatedLinkCopyProtocol.WriteMessageAsync(pipe, request, communicationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (communicationToken.IsCancellationRequested)
        {
            throw new TimeoutException("link operation helper communication timeout", ex);
        }

        Task<ElevatedLinkCopyResponse> responseTask =
            ElevatedLinkCopyProtocol.ReadMessageAsync<ElevatedLinkCopyResponse>(pipe, communicationToken);
        using var stopWriterLifetime = CancellationTokenSource.CreateLinkedTokenSource(communicationToken);
        Task stopNotificationTask = SendStopWhenRequestedAsync();
        try
        {
            ElevatedLinkCopyResponse response = await responseTask.ConfigureAwait(false);
            try
            {
                await stopNotificationTask.ConfigureAwait(false);
            }
            catch when (responseTask.IsCompletedSuccessfully)
            {
                // A complete helper response wins a race with a late stop notification.
            }
            return response;
        }
        catch (OperationCanceledException ex) when (communicationToken.IsCancellationRequested)
        {
            stopWriterLifetime.Cancel();
            try { await stopNotificationTask.ConfigureAwait(false); }
            catch { }
            throw new TimeoutException("link operation helper communication timeout", ex);
        }
        catch
        {
            stopWriterLifetime.Cancel();
            try { await stopNotificationTask.ConfigureAwait(false); }
            catch { }
            throw;
        }

        async Task SendStopWhenRequestedAsync()
        {
            Task winner = await Task.WhenAny(stopRequested.Task, responseTask).ConfigureAwait(false);
            if (winner == responseTask || responseTask.IsCompleted) return;
            await ElevatedLinkCopyProtocol.WriteMessageAsync(
                pipe,
                new ElevatedLinkCopyStopRequest
                {
                    ProtocolVersion = ProtocolVersion,
                    OperationId = request.OperationId
                },
                stopWriterLifetime.Token).ConfigureAwait(false);
        }
    }

    internal static void ValidateResponse(ElevatedLinkCopyResponse response, IReadOnlyList<ElevatedLinkCopyItem> items, string operationId)
    {
        if (response.ProtocolVersion != ProtocolVersion ||
            !string.Equals(response.OperationId, operationId, StringComparison.Ordinal))
        {
            throw new InvalidDataException("link operation helper response mismatch");
        }

        var expectedIds = items.Select(item => item.ItemId).ToHashSet(StringComparer.Ordinal);
        var responseIds = response.Results.Select(result => result.ItemId).ToList();
        if (responseIds.Count != expectedIds.Count ||
            responseIds.Distinct(StringComparer.Ordinal).Count() != responseIds.Count ||
            responseIds.Any(id => !expectedIds.Contains(id)))
        {
            throw new InvalidDataException("link operation helper response items mismatch");
        }

        foreach (ElevatedLinkCopyResult result in response.Results)
        {
            if (result.Status is not ("success" or "failed" or "unsupported" or "not_started"))
                throw new InvalidDataException("link operation helper returned an invalid status");
            if (result.Status == "not_started" && !response.Canceled)
                throw new InvalidDataException("not-started link result requires a canceled response");
            ElevatedLinkCopyItem item = items.First(candidate => candidate.ItemId == result.ItemId);
            if (result.Status != "success") continue;
            if (string.IsNullOrWhiteSpace(result.ResultingKind) || string.IsNullOrWhiteSpace(result.LinkTarget))
                throw new InvalidDataException("successful link result is incomplete");
            if (!ReparsePointHelper.IsReparsePoint(item.DestinationPath) ||
                !string.Equals(GetKind(item.DestinationPath), result.ResultingKind, StringComparison.Ordinal) ||
                !string.Equals(ReparsePointHelper.GetLinkTarget(item.DestinationPath), result.LinkTarget, StringComparison.Ordinal))
            {
                throw new InvalidDataException("destination link verification failed in client");
            }
        }
    }

    private static string GetKind(string path)
    {
        return ReparsePointHelper.GetReparseTag(path) switch
        {
            0xA000000C when ReparsePointHelper.IsDirectory(path) => "DirectorySymbolicLink",
            0xA000000C => "FileSymbolicLink",
            0xA0000003 => "Junction",
            _ => "Unsupported"
        };
    }
}

internal sealed class ElevatedLinkCopyCanceledException : OperationCanceledException
{
    public ElevatedLinkCopyCanceledException()
        : base("link operation helper was canceled at the UAC prompt") { }
}

internal sealed class ElevatedLinkCopyRequestNotSentException : IOException
{
    public ElevatedLinkCopyRequestNotSentException(string message, Exception innerException)
        : base(message, innerException) { }
}

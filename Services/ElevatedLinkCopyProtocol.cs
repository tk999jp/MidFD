using System.Text.Json;
using System.Text.Json.Serialization;

namespace MidFD.FileOperationHelperProtocol;

internal static class ElevatedLinkCopyProtocol
{
    internal const int CurrentVersion = 2;

    internal static async Task WriteMessageAsync<T>(Stream stream, T value, CancellationToken cancellationToken)
    {
        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(value);
        await stream.WriteAsync(BitConverter.GetBytes(payload.Length), cancellationToken).ConfigureAwait(false);
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<T> ReadMessageAsync<T>(Stream stream, CancellationToken cancellationToken)
    {
        byte[] lengthBuffer = new byte[4];
        await ReadExactlyAsync(stream, lengthBuffer, cancellationToken).ConfigureAwait(false);
        int length = BitConverter.ToInt32(lengthBuffer);
        if (length <= 0 || length > 1_048_576)
            throw new InvalidDataException("invalid helper message length");
        byte[] payload = new byte[length];
        await ReadExactlyAsync(stream, payload, cancellationToken).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(payload)
            ?? throw new InvalidDataException("empty helper message");
    }

    internal static async Task<ElevatedLinkCopyResponse> ProcessRequestAsync(
        Stream pipe,
        ElevatedLinkCopyRequest request,
        Func<ElevatedLinkCopyItem, ValueTask<ElevatedLinkCopyResult>> processItemAsync,
        CancellationToken helperLifetimeToken,
        Action<ElevatedLinkCopyResponse>? onResponseWriteFailure = null,
        Action? onStopAccepted = null)
    {
        using var stopReaderLifetime = CancellationTokenSource.CreateLinkedTokenSource(helperLifetimeToken);
        int stopRequested = 0;
        Task stopReaderTask = ReadStopRequestAsync();

        var response = new ElevatedLinkCopyResponse
        {
            ProtocolVersion = CurrentVersion,
            OperationId = request.OperationId
        };

        try
        {
            for (int index = 0; index < request.Items.Count; index++)
            {
                helperLifetimeToken.ThrowIfCancellationRequested();
                await ThrowIfStopReaderFailedAsync().ConfigureAwait(false);
                if (Volatile.Read(ref stopRequested) != 0)
                {
                    response.Canceled = true;
                    for (int remaining = index; remaining < request.Items.Count; remaining++)
                    {
                        response.Results.Add(new ElevatedLinkCopyResult
                        {
                            ItemId = request.Items[remaining].ItemId,
                            Status = "not_started"
                        });
                    }
                    break;
                }

                ElevatedLinkCopyResult result = await processItemAsync(request.Items[index]).ConfigureAwait(false);
                response.Results.Add(result);
            }

            helperLifetimeToken.ThrowIfCancellationRequested();
            await ThrowIfStopReaderFailedAsync().ConfigureAwait(false);
            try
            {
                await WriteMessageAsync(pipe, response, helperLifetimeToken).ConfigureAwait(false);
            }
            catch
            {
                onResponseWriteFailure?.Invoke(response);
                throw;
            }

            return response;
        }
        finally
        {
            stopReaderLifetime.Cancel();
            try
            {
                await stopReaderTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopReaderLifetime.IsCancellationRequested)
            {
            }
            catch (Exception) when (stopReaderLifetime.IsCancellationRequested)
            {
            }
        }

        async Task ReadStopRequestAsync()
        {
            ElevatedLinkCopyStopRequest stop = await ReadMessageAsync<ElevatedLinkCopyStopRequest>(
                pipe, stopReaderLifetime.Token).ConfigureAwait(false);
            if (stop.ProtocolVersion != CurrentVersion ||
                !string.Equals(stop.OperationId, request.OperationId, StringComparison.Ordinal))
            {
                throw new InvalidDataException("link operation helper stop request mismatch");
            }

            Volatile.Write(ref stopRequested, 1);
            onStopAccepted?.Invoke();
        }

        async Task ThrowIfStopReaderFailedAsync()
        {
            if (stopReaderTask.IsFaulted || stopReaderTask.IsCanceled)
                await stopReaderTask.ConfigureAwait(false);
        }
    }

    private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int offset = 0;
        while (offset < buffer.Length)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0) throw new EndOfStreamException();
            offset += read;
        }
    }
}

public sealed class ElevatedLinkCopyRequest
{
    public int ProtocolVersion { get; init; }
    public string OperationId { get; init; } = string.Empty;
    public int ParentProcessId { get; init; }
    public List<ElevatedLinkCopyItem> Items { get; init; } = new();
}

public sealed class ElevatedLinkCopyItem
{
    public string ItemId { get; init; } = string.Empty;
    public string SourcePath { get; init; } = string.Empty;
    public string DestinationPath { get; init; } = string.Empty;
    public string ExpectedKind { get; init; } = string.Empty;
}

public sealed class ElevatedLinkCopyResponse
{
    public int ProtocolVersion { get; init; }
    public string OperationId { get; init; } = string.Empty;
    public bool Canceled { get; set; }
    public List<ElevatedLinkCopyResult> Results { get; init; } = new();

    // Parent-local process diagnostics. This is deliberately excluded from the wire payload:
    // a validated response remains usable even when helper shutdown is abnormal.
    [JsonIgnore]
    public string? ParentSideFailureMessage { get; set; }
}

public sealed class ElevatedLinkCopyStopRequest
{
    public int ProtocolVersion { get; init; }
    public string OperationId { get; init; } = string.Empty;
}

public sealed class ElevatedLinkCopyResult
{
    public string ItemId { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public int NativeErrorCode { get; init; }
    public string ErrorMessage { get; init; } = string.Empty;
    public string ResultingKind { get; init; } = string.Empty;
    public string? LinkTarget { get; init; }
}

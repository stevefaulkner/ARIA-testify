using System.IO;
using System.IO.Pipes;
using System.Text.Json;
using AriaTestify.Core;
using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.Services;

public sealed class BrowserPipeServer : IAsyncDisposable
{
    private readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        PropertyNameCaseInsensitive = true
    };
    private CancellationTokenSource? _cancellation;
    private Task? _serverTask;

    public event EventHandler<BrowserObservation>? ObservationReceived;

    public bool IsRunning => _serverTask is { IsCompleted: false };

    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        _cancellation = new CancellationTokenSource();
        _serverTask = Task.Run(() => RunAsync(_cancellation.Token));
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(
                    PipeProtocol.PipeName,
                    PipeDirection.In,
                    NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

                await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);
                using var reader = new StreamReader(server);
                while (!cancellationToken.IsCancellationRequested && server.IsConnected)
                {
                    var line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                    if (line is null)
                    {
                        break;
                    }

                    var observation = JsonSerializer.Deserialize<BrowserObservation>(line, _jsonOptions);
                    if (observation is not null)
                    {
                        ObservationReceived?.Invoke(this, observation);
                    }
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (IOException)
            {
                await Task.Delay(100, cancellationToken).ConfigureAwait(false);
            }
            catch (JsonException)
            {
                // Ignore malformed extension messages and keep listening.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_cancellation is not null)
        {
            await _cancellation.CancelAsync();
        }

        if (_serverTask is not null)
        {
            try
            {
                await _serverTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
        }

        _cancellation?.Dispose();
    }
}

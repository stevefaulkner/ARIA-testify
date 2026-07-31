using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using AriaTestify.Core.Models;

namespace AriaTestify.LiveMonitor.Services;

public sealed class UiaMonitorService : IDisposable
{
    private static readonly TimeSpan SlowRegistrationThreshold = TimeSpan.FromSeconds(30);
    private readonly InputHookService _inputHooks;
    private readonly object _stateGate = new();
    private readonly Dictionary<UiaEventKind, WorkerState> _workers = [];
    private readonly List<string> _startupWarnings = [];
    private CancellationTokenSource? _startupCancellation;
    private bool _running;
    private bool _starting;
    private bool _liveRegionSubscribed;
    private bool _notificationSubscribed;
    private bool _inputHooksAvailable;
    private int _generation;

    public UiaMonitorService(InputHookService inputHooks)
    {
        _inputHooks = inputHooks;
    }

    public event EventHandler<AnnouncementRecord>? AnnouncementCaptured;
    public event EventHandler? StatusChanged;

    public bool IsRunning
    {
        get
        {
            lock (_stateGate)
            {
                return _running;
            }
        }
    }

    public bool IsStarting
    {
        get
        {
            lock (_stateGate)
            {
                return _starting;
            }
        }
    }

    public bool LiveRegionMonitoringAvailable
    {
        get
        {
            lock (_stateGate)
            {
                return _liveRegionSubscribed;
            }
        }
    }

    public bool NotificationMonitoringAvailable
    {
        get
        {
            lock (_stateGate)
            {
                return _notificationSubscribed;
            }
        }
    }

    public string LiveRegionListenerStatus
    {
        get
        {
            lock (_stateGate)
            {
                return GetListenerStatusLocked(UiaEventKind.LiveRegion);
            }
        }
    }

    public string NotificationListenerStatus
    {
        get
        {
            lock (_stateGate)
            {
                return GetListenerStatusLocked(UiaEventKind.Notification);
            }
        }
    }

    public bool InputCorrelationAvailable
    {
        get
        {
            lock (_stateGate)
            {
                return _inputHooksAvailable;
            }
        }
    }

    public IReadOnlyList<string> StartupWarnings
    {
        get
        {
            lock (_stateGate)
            {
                return _startupWarnings.ToArray();
            }
        }
    }

    public string StatusSummary
    {
        get
        {
            lock (_stateGate)
            {
                var status = BuildEventStatusLocked();
                return _inputHooksAvailable || !_running
                    ? status
                    : $"{status}; Windows input correlation unavailable";
            }
        }
    }

    public Task StartAsync()
    {
        int generation;
        CancellationToken cancellationToken;

        lock (_stateGate)
        {
            if (_running || _starting)
            {
                return Task.CompletedTask;
            }

            _generation++;
            generation = _generation;
            _running = false;
            _starting = true;
            _liveRegionSubscribed = false;
            _notificationSubscribed = false;
            _inputHooksAvailable = false;
            _startupWarnings.Clear();
            _startupCancellation?.Dispose();
            _startupCancellation = new CancellationTokenSource();
            cancellationToken = _startupCancellation.Token;
        }

        RaiseStatusChanged();

        try
        {
            try
            {
                _inputHooks.Start();
                lock (_stateGate)
                {
                    if (generation == _generation)
                    {
                        _inputHooksAvailable = true;
                    }
                }
            }
            catch (Exception ex)
            {
                AddStartupWarning($"Windows input correlation could not be started: {FlattenException(ex)}");
            }

            StartWorker(UiaEventKind.Notification, generation, cancellationToken);
            StartWorker(UiaEventKind.LiveRegion, generation, cancellationToken);

            lock (_stateGate)
            {
                if (generation != _generation)
                {
                    return Task.CompletedTask;
                }

                RecalculateStateLocked();
                if (!_running)
                {
                    throw new InvalidOperationException(
                        "Neither isolated UI Automation listener process could be started. " +
                        string.Join(" ", _startupWarnings));
                }
            }

            RaiseStatusChanged();
            return Task.CompletedTask;
        }
        catch
        {
            WorkerState[] workers;
            lock (_stateGate)
            {
                workers = _workers.Values.Where(worker => worker.Generation == generation).ToArray();
                foreach (var worker in workers)
                {
                    _workers.Remove(worker.Kind);
                }

                if (generation == _generation)
                {
                    _starting = false;
                    _running = false;
                    _liveRegionSubscribed = false;
                    _notificationSubscribed = false;
                }
            }

            foreach (var worker in workers)
            {
                StopWorker(worker);
                worker.Dispose();
            }

            _inputHooks.Stop();
            RaiseStatusChanged();
            throw;
        }
    }

    public void Stop()
    {
        WorkerState[] workers;
        lock (_stateGate)
        {
            _generation++;
            _startupCancellation?.Cancel();
            workers = _workers.Values.ToArray();
            _workers.Clear();
            _running = false;
            _starting = false;
            _liveRegionSubscribed = false;
            _notificationSubscribed = false;
            _inputHooksAvailable = false;
        }

        foreach (var worker in workers)
        {
            StopWorker(worker);
            worker.Dispose();
        }

        _inputHooks.Stop();
        RaiseStatusChanged();
    }

    private void StartWorker(UiaEventKind kind, int generation, CancellationToken cancellationToken)
    {
        var state = CreateWorker(kind, generation);

        lock (_stateGate)
        {
            if (generation != _generation)
            {
                state.Dispose();
                return;
            }

            _workers[kind] = state;
        }

        try
        {
            if (!state.Process.Start())
            {
                AddStartupWarning($"The {DescribeKind(kind)} listener process could not be started.");
                RemoveAndDisposeWorker(kind, state);
                return;
            }

            state.Process.BeginOutputReadLine();
            state.Process.BeginErrorReadLine();
            _ = ObserveSlowRegistrationAsync(state, cancellationToken);
        }
        catch (Exception ex)
        {
            AddStartupWarning($"The {DescribeKind(kind)} listener failed to launch: {FlattenException(ex)}");
            StopWorker(state);
            RemoveAndDisposeWorker(kind, state);
        }
    }

    private async Task ObserveSlowRegistrationAsync(WorkerState state, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SlowRegistrationThreshold, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        bool stillStarting;
        lock (_stateGate)
        {
            stillStarting = state.Generation == _generation &&
                _workers.TryGetValue(state.Kind, out var current) &&
                ReferenceEquals(current, state) &&
                !state.IsReady &&
                !state.HasExited;
        }

        if (stillStarting)
        {
            AddStartupWarning(
                $"The {DescribeKind(state.Kind)} listener is still registering with Windows UI Automation after " +
                $"{SlowRegistrationThreshold.TotalSeconds:0} seconds. Monitoring remains enabled and the listener may become available later. " +
                "Turn the Monitoring switch off to cancel it.");
        }
    }

    private WorkerState CreateWorker(UiaEventKind kind, int generation)
    {
        var processPath = Environment.ProcessPath
            ?? throw new InvalidOperationException("The application executable path is unavailable.");

        var startInfo = new ProcessStartInfo
        {
            FileName = processPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
        {
            var entryAssemblyName = Assembly.GetEntryAssembly()?.GetName().Name;
            if (string.IsNullOrWhiteSpace(entryAssemblyName))
            {
                throw new InvalidOperationException("The application assembly name is unavailable for the UI Automation worker.");
            }

            var entryAssemblyPath = Path.Combine(AppContext.BaseDirectory, $"{entryAssemblyName}.dll");
            if (!File.Exists(entryAssemblyPath))
            {
                throw new FileNotFoundException(
                    "The application assembly could not be found for the UI Automation worker.",
                    entryAssemblyPath);
            }

            startInfo.ArgumentList.Add(entryAssemblyPath);
        }

        startInfo.ArgumentList.Add("--uia-worker");
        startInfo.ArgumentList.Add(kind.ToString());
        startInfo.ArgumentList.Add(Environment.ProcessId.ToString());

        var state = new WorkerState(kind, generation, new Process { StartInfo = startInfo, EnableRaisingEvents = true });
        state.Process.OutputDataReceived += (_, args) => HandleWorkerOutput(state, args.Data);
        state.Process.ErrorDataReceived += (_, args) => HandleWorkerError(state, args.Data);
        state.Process.Exited += (_, _) => HandleWorkerExit(state);
        return state;
    }

    private void HandleWorkerOutput(WorkerState state, string? line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        UiaWorkerMessage? message;
        try
        {
            message = JsonSerializer.Deserialize<UiaWorkerMessage>(line);
        }
        catch (Exception ex)
        {
            if (IsCurrentWorker(state))
            {
                AddStartupWarning($"The {DescribeKind(state.Kind)} listener returned invalid data: {FlattenException(ex)}");
            }
            return;
        }

        if (message is null || !IsCurrentWorker(state))
        {
            return;
        }

        switch (message.Type)
        {
            case "ready":
                int processId;
                lock (_stateGate)
                {
                    if (!IsCurrentWorkerLocked(state))
                    {
                        return;
                    }

                    state.IsReady = true;
                    SetCapabilityLocked(state.Kind, true);
                    RecalculateStateLocked();
                    processId = state.Process.Id;
                }

                DiagnosticLogService.Write("Monitoring", $"{DescribeKind(state.Kind)} listener ready; process ID {processId}.");
                RaiseStatusChanged();
                break;

            case "record" when message.Record is not null:
                CorrelateWindowsInput(message.Record);
                AnnouncementCaptured?.Invoke(this, message.Record);
                break;

            case "error":
                AddStartupWarning(
                    $"The {DescribeKind(state.Kind)} listener reported an error: " +
                    (string.IsNullOrWhiteSpace(message.Message) ? "Unknown worker error." : message.Message));
                break;
        }
    }

    private void HandleWorkerError(WorkerState state, string? line)
    {
        if (!string.IsNullOrWhiteSpace(line) && IsCurrentWorker(state))
        {
            AddStartupWarning($"The {DescribeKind(state.Kind)} listener wrote: {line.Trim()}");
        }
    }

    private void HandleWorkerExit(WorkerState state)
    {
        var shouldReport = false;
        lock (_stateGate)
        {
            state.HasExited = true;
            if (IsCurrentWorkerLocked(state))
            {
                _workers.Remove(state.Kind);
                SetCapabilityLocked(state.Kind, false);
                RecalculateStateLocked();
                shouldReport = !state.StopRequested;
            }
        }

        if (shouldReport)
        {
            var detail = state.IsReady ? "stopped unexpectedly" : "exited before UI Automation registration completed";
            AddStartupWarning($"The {DescribeKind(state.Kind)} listener {detail}.");
        }

        state.Dispose();
        RaiseStatusChanged();
    }

    private bool IsCurrentWorker(WorkerState state)
    {
        lock (_stateGate)
        {
            return IsCurrentWorkerLocked(state);
        }
    }

    private bool IsCurrentWorkerLocked(WorkerState state)
    {
        return state.Generation == _generation &&
            _workers.TryGetValue(state.Kind, out var current) &&
            ReferenceEquals(current, state);
    }

    private void RecalculateStateLocked()
    {
        _running = _workers.Count > 0;
        _starting = _workers.Values.Any(worker => !worker.IsReady && !worker.HasExited);
    }

    private string GetListenerStatusLocked(UiaEventKind kind)
    {
        var subscribed = kind == UiaEventKind.LiveRegion
            ? _liveRegionSubscribed
            : _notificationSubscribed;

        if (subscribed)
        {
            return "Available";
        }

        return _workers.TryGetValue(kind, out var worker) && !worker.HasExited
            ? "Starting"
            : "Unavailable";
    }

    private string BuildEventStatusLocked()
    {
        if (!_running)
        {
            return "UI Automation monitoring is not running";
        }

        var liveStarting = _workers.TryGetValue(UiaEventKind.LiveRegion, out var liveWorker) &&
            !liveWorker.IsReady && !liveWorker.HasExited;
        var notificationStarting = _workers.TryGetValue(UiaEventKind.Notification, out var notificationWorker) &&
            !notificationWorker.IsReady && !notificationWorker.HasExited;

        if (_liveRegionSubscribed && _notificationSubscribed)
        {
            return "Monitoring UIA live-region and notification events";
        }

        if (_liveRegionSubscribed && notificationStarting)
        {
            return "Monitoring UIA live-region events; notification listener is still starting";
        }

        if (_notificationSubscribed && liveStarting)
        {
            return "Monitoring UIA notification events; live-region listener is still starting";
        }

        if (liveStarting && notificationStarting)
        {
            return "Starting UIA live-region and notification listeners";
        }

        if (_liveRegionSubscribed)
        {
            return "Monitoring UIA live-region events; notification events unavailable";
        }

        if (_notificationSubscribed)
        {
            return "Monitoring UIA notification events; live-region events unavailable";
        }

        if (liveStarting)
        {
            return "Starting the UIA live-region listener; notification events unavailable";
        }

        if (notificationStarting)
        {
            return "Starting the UIA notification listener; live-region events unavailable";
        }

        return "UI Automation listener processes are running but have not registered";
    }

    private void CorrelateWindowsInput(AnnouncementRecord record)
    {
        var input = _inputHooks.GetRecent(TimeSpan.FromSeconds(3));
        if (input is null)
        {
            if (record.TriggerConfidence.Length == 0)
            {
                record.TriggerConfidence = "No recent Windows input";
            }
            return;
        }

        record.TriggerEvent = input.EventName;
        record.TriggerElement = string.Join(
            " | ",
            new[] { input.Details, input.ElementDescription }.Where(value => !string.IsNullOrWhiteSpace(value)));
        record.TriggerConfidence = "Inferred from recent Windows input";
    }

    private void SetCapabilityLocked(UiaEventKind kind, bool available)
    {
        if (kind == UiaEventKind.LiveRegion)
        {
            _liveRegionSubscribed = available;
        }
        else
        {
            _notificationSubscribed = available;
        }
    }

    private void RemoveAndDisposeWorker(UiaEventKind kind, WorkerState state)
    {
        lock (_stateGate)
        {
            if (_workers.TryGetValue(kind, out var current) && ReferenceEquals(current, state))
            {
                _workers.Remove(kind);
                RecalculateStateLocked();
            }
        }

        state.Dispose();
    }

    private static void StopWorker(WorkerState state)
    {
        state.StopRequested = true;
        try
        {
            if (!state.Process.HasExited)
            {
                try
                {
                    state.Process.StandardInput.WriteLine("stop");
                    state.Process.StandardInput.Flush();
                }
                catch
                {
                }

                if (!state.Process.WaitForExit(1500))
                {
                    state.Process.Kill(true);
                    state.Process.WaitForExit(1500);
                }
            }
        }
        catch
        {
            try
            {
                if (!state.Process.HasExited)
                {
                    state.Process.Kill(true);
                }
            }
            catch
            {
            }
        }
    }

    private void AddStartupWarning(string warning)
    {
        lock (_stateGate)
        {
            if (!_startupWarnings.Contains(warning, StringComparer.OrdinalIgnoreCase))
            {
                _startupWarnings.Add(warning);
            }
        }

        DiagnosticLogService.Write("Monitoring warning", warning);
        RaiseStatusChanged();
    }

    private void RaiseStatusChanged()
    {
        try
        {
            StatusChanged?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            DiagnosticLogService.Write("Status notification failure", ex);
        }
    }

    private static string DescribeKind(UiaEventKind kind) => kind == UiaEventKind.LiveRegion
        ? "live-region"
        : "notification";

    private static string FlattenException(Exception exception)
    {
        var messages = new List<string>();
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (!string.IsNullOrWhiteSpace(current.Message) &&
                !messages.Contains(current.Message, StringComparer.OrdinalIgnoreCase))
            {
                messages.Add(current.Message.Trim());
            }
        }

        return messages.Count == 0 ? exception.GetType().Name : string.Join(" -> ", messages);
    }

    public void Dispose()
    {
        Stop();
        _startupCancellation?.Dispose();
        GC.SuppressFinalize(this);
    }

    private sealed class WorkerState : IDisposable
    {
        private int _disposed;

        public WorkerState(UiaEventKind kind, int generation, Process process)
        {
            Kind = kind;
            Generation = generation;
            Process = process;
        }

        public UiaEventKind Kind { get; }
        public int Generation { get; }
        public Process Process { get; }
        public bool IsReady { get; set; }
        public bool StopRequested { get; set; }
        public bool HasExited { get; set; }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
            {
                Process.Dispose();
            }
        }
    }
}

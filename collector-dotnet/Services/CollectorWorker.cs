using Microsoft.Extensions.Options;
using ServerMonitor.Worker.Options;

namespace ServerMonitor.Worker.Services;

public sealed class CollectorWorker : BackgroundService
{
    private readonly ILogger<CollectorWorker> _logger;
    private readonly CollectorOptions _options;
    private readonly MonitoringRepository _repository;
    private readonly MonitoringCollector _collector;
    private readonly FileScanService _fileScanService;
    private readonly AlertBuilder _alertBuilder;
    private readonly SemaphoreSlim _cycleGate = new(1, 1);

    private long _serverId;
    private int _cycle;

    public CollectorWorker(
        ILogger<CollectorWorker> logger,
        IOptions<CollectorOptions> options,
        MonitoringRepository repository,
        MonitoringCollector collector,
        FileScanService fileScanService,
        AlertBuilder alertBuilder)
    {
        _logger = logger;
        _options = options.Value;
        _repository = repository;
        _collector = collector;
        _fileScanService = fileScanService;
        _alertBuilder = alertBuilder;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Try to prepare database schema and register this server. If the DB is
        // unavailable at startup we don't fail, run the collector and keep
        // attempting to reconnect periodically.
        try
        {
            await _repository.EnsureSchemaAsync();
            _serverId = await _repository.EnsureServerAsync();
            await _repository.PurgeFileArtifactsAsync(_serverId);
            _logger.LogInformation("Database initialized. serverId={ServerId}", _serverId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Database initialization failed, running in offline mode. Will retry periodically.");
            Console.Error.WriteLine($"Database initialization failed: {ex.Message}");
            _serverId = 0;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var cycleNumber = _cycle + 1;

            await _cycleGate.WaitAsync(stoppingToken);
            try
            {
                await RunCycleAsync(cycleNumber, stoppingToken);
                _cycle = cycleNumber;
            }
            finally
            {
                _cycleGate.Release();
            }

            await Task.Delay(TimeSpan.FromSeconds(Math.Max(_options.SampleIntervalSeconds, 1)), stoppingToken);
        }
    }

    private async Task RunCycleAsync(int cycleNumber, CancellationToken stoppingToken)
    {
        try
        {
            var snapshot = await _collector.CollectAsync(stoppingToken);
            var scan = ShouldScanFiles(cycleNumber)
                ? await _fileScanService.ScanAsync(_options.WatchDirectories, _options.LargeFileThresholdMb, _options.StaleFileDays, stoppingToken)
                : new Models.FileScanResult();

            var alerts = _alertBuilder.Build(snapshot, scan, _options.CriticalProcesses, _options.CriticalServices, _options.DefaultAlertOwner);
            if (_serverId != 0)
            {
                try
                {
                    var snapshotId = await _repository.InsertSnapshotAsync(_serverId, snapshot);
                    await _repository.InsertDetailsAsync(_serverId, snapshotId, snapshot, scan, alerts);
                }
                catch (Exception dbEx)
                {
                    _logger.LogError(dbEx, "Failed to write snapshot to database, switching to offline mode.");
                    Console.Error.WriteLine($"DB write failed: {dbEx.Message}");
                    _serverId = 0;
                }
            }
            else
            {
                _logger.LogWarning("Skipping database write because collector is offline (no DB connection).");
            }

            _logger.LogInformation("Collector cycle {Cycle} stored. Alerts: {AlertCount}", cycleNumber, alerts.Count);
            Console.WriteLine($"collector cycle {cycleNumber} stored. alerts={alerts.Count}");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Collector cycle {Cycle} failed", cycleNumber);
            Console.Error.WriteLine($"collector cycle {cycleNumber} failed: {ex}");
        }

        // Retry only after the current cycle has fully ended.
        if (_serverId == 0 && cycleNumber % 6 == 0 && !stoppingToken.IsCancellationRequested)
        {
            try
            {
                await _repository.EnsureSchemaAsync();
                _serverId = await _repository.EnsureServerAsync();
                await _repository.PurgeFileArtifactsAsync(_serverId);
                _logger.LogInformation("Reconnected to database. serverId={ServerId}", _serverId);
                Console.WriteLine("Reconnected to database.");
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Reconnect attempt failed");
            }
        }
    }

    private bool ShouldScanFiles(int cycleNumber) => cycleNumber % Math.Max(_options.FileScanEveryCycles, 1) == 0;
}

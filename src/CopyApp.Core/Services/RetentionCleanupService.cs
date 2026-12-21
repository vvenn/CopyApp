using CopyApp.Core.Data;

namespace CopyApp.Core.Services;

public sealed class RetentionCleanupService : IDisposable
{
    private readonly HistoryRepository _historyRepository;
    private readonly Func<int> _getRetentionDays;
    private readonly TimeSpan _interval;
    private Timer? _timer;
    private int _isRunning;

    public event EventHandler<int>? ItemsPurged;

    public RetentionCleanupService(
        HistoryRepository historyRepository,
        Func<int> getRetentionDays,
        TimeSpan? interval = null)
    {
        _historyRepository = historyRepository;
        _getRetentionDays = getRetentionDays;
        _interval = interval ?? TimeSpan.FromHours(1);
    }

    public void Start()
    {
        _timer?.Dispose();
        _timer = new Timer(async _ => await RunCleanupAsync(), null, TimeSpan.FromSeconds(5), _interval);
    }

    public async Task<int> RunCleanupAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _isRunning, 1) == 1)
        {
            return 0;
        }

        try
        {
            var retentionDays = _getRetentionDays();
            if (retentionDays <= 0)
            {
                return 0;
            }

            var deleted = await _historyRepository.DeleteExpiredAsync(retentionDays, cancellationToken: cancellationToken);
            if (deleted > 0)
            {
                ItemsPurged?.Invoke(this, deleted);
            }

            return deleted;
        }
        catch
        {
            return 0;
        }
        finally
        {
            Interlocked.Exchange(ref _isRunning, 0);
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _timer = null;
    }
}

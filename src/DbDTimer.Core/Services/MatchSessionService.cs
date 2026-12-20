using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;

namespace DbDTimer.Core.Services;

/// <summary>
/// Управляет жизненным циклом активного матча 1v1 и пронумерованных попыток (1, 2, 3…).
/// Работает поверх существующего ITimerService и IDownDetector, не дублируя логику отсчёта времени.
/// </summary>
public sealed class MatchSessionService
{
    private readonly IDuelMatchRepository _matchRepository;
    private readonly IAttemptRepository _attemptRepository;
    private readonly object _lock = new();

    private DuelMatch? _activeMatch;
    private List<Attempt> _activeAttempts = new();
    private bool _isAttemptInProgress;
    private bool _currentAttemptSaved;
    private int _currentAttemptNumber;
    private DateTime _currentAttemptStartedAtUtc;

    public MatchSessionService(
        IDuelMatchRepository matchRepository,
        IAttemptRepository attemptRepository)
    {
        _matchRepository = matchRepository;
        _attemptRepository = attemptRepository;
    }

    public event EventHandler? SessionChanged;

    public DuelMatch? ActiveMatch
    {
        get
        {
            lock (_lock)
            {
                return _activeMatch;
            }
        }
    }

    public bool IsAttemptInProgress
    {
        get
        {
            lock (_lock)
            {
                return _isAttemptInProgress && !_currentAttemptSaved;
            }
        }
    }

    public int? CurrentAttemptNumber
    {
        get
        {
            lock (_lock)
            {
                if (_activeMatch is null)
                {
                    return null;
                }

                return _isAttemptInProgress
                    ? _currentAttemptNumber
                    : _activeAttempts.Count == 0
                        ? 1
                        : _activeAttempts.Max(a => a.AttemptNumber) + 1;
            }
        }
    }

    public IReadOnlyList<Attempt> ActiveMatchAttempts
    {
        get
        {
            lock (_lock)
            {
                return _activeAttempts.ToList();
            }
        }
    }

    public DuelMatch StartMatch(int survivorPlayerId, int killerPlayerId, int killerId, DateTime? startedAtUtc = null)
    {
        DuelMatch match;
        lock (_lock)
        {
            if (_activeMatch is not null)
            {
                throw new InvalidOperationException("Активный матч уже запущен. Сначала завершите его.");
            }

            match = new DuelMatch
            {
                SurvivorPlayerId = survivorPlayerId,
                KillerPlayerId = killerPlayerId,
                KillerId = killerId,
                StartedAt = startedAtUtc ?? DateTime.UtcNow,
                Status = MatchStatus.Active,
            };

            _matchRepository.Add(match);
            _activeMatch = match;
            _activeAttempts = new List<Attempt>();
            _isAttemptInProgress = false;
            _currentAttemptSaved = false;
            _currentAttemptNumber = 0;
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
        return match;
    }

    /// <summary>Открывает новую попытку в активном матче. Возвращает false, если попытка уже идёт или матча нет.</summary>
    public bool BeginAttempt(DateTime? startedAtUtc = null)
    {
        lock (_lock)
        {
            if (_activeMatch is null || (_isAttemptInProgress && !_currentAttemptSaved))
            {
                return false;
            }

            _currentAttemptNumber = _attemptRepository.GetNextAttemptNumber(_activeMatch.Id);
            _currentAttemptStartedAtUtc = startedAtUtc ?? DateTime.UtcNow;
            _isAttemptInProgress = true;
            _currentAttemptSaved = false;
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Сохраняет завершённую попытку. Защищено от двойного сохранения одной и той же попытки.
    /// </summary>
    public Attempt? RecordCompletedAttempt(TimeSpan duration, string source, DateTime? endedAtUtc = null)
    {
        Attempt attempt;
        lock (_lock)
        {
            if (_activeMatch is null || !_isAttemptInProgress || _currentAttemptSaved)
            {
                return null;
            }

            attempt = new Attempt
            {
                MatchId = _activeMatch.Id,
                AttemptNumber = _currentAttemptNumber,
                StartedAt = _currentAttemptStartedAtUtc,
                EndedAt = endedAtUtc ?? DateTime.UtcNow,
                DurationMs = (long)Math.Max(0, duration.TotalMilliseconds),
                Status = AttemptStatus.Completed,
                Source = string.IsNullOrWhiteSpace(source) ? "manual" : source,
            };

            _attemptRepository.Add(attempt);
            _currentAttemptSaved = true;
            _isAttemptInProgress = false;
            _activeAttempts = _attemptRepository.GetByMatchId(_activeMatch.Id).ToList();
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
        return attempt;
    }

    /// <summary>Сохраняет текущую открытую попытку как незавершённую (например, при досрочном завершении матча).</summary>
    public Attempt? RecordIncompleteAttempt(TimeSpan? elapsed = null, string source = "manual", DateTime? endedAtUtc = null)
    {
        Attempt attempt;
        lock (_lock)
        {
            if (_activeMatch is null || !_isAttemptInProgress || _currentAttemptSaved)
            {
                return null;
            }

            attempt = new Attempt
            {
                MatchId = _activeMatch.Id,
                AttemptNumber = _currentAttemptNumber,
                StartedAt = _currentAttemptStartedAtUtc,
                EndedAt = endedAtUtc ?? DateTime.UtcNow,
                DurationMs = elapsed is TimeSpan t ? (long)Math.Max(0, t.TotalMilliseconds) : null,
                Status = AttemptStatus.Incomplete,
                Source = string.IsNullOrWhiteSpace(source) ? "manual" : source,
            };

            _attemptRepository.Add(attempt);
            _currentAttemptSaved = true;
            _isAttemptInProgress = false;
            _activeAttempts = _attemptRepository.GetByMatchId(_activeMatch.Id).ToList();
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
        return attempt;
    }

    /// <summary>Отбрасывает текущую несохранённую попытку (например, случайный фальстарт по F9).</summary>
    public void DiscardOpenAttempt()
    {
        bool changed;
        lock (_lock)
        {
            changed = _isAttemptInProgress && !_currentAttemptSaved;
            _isAttemptInProgress = false;
            _currentAttemptSaved = false;
        }

        if (changed)
        {
            SessionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void UpdateAttempt(Attempt attempt)
    {
        lock (_lock)
        {
            _attemptRepository.Update(attempt);
            if (_activeMatch is not null && attempt.MatchId == _activeMatch.Id)
            {
                _activeAttempts = _attemptRepository.GetByMatchId(_activeMatch.Id).ToList();
            }
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DeleteAttempt(int attemptId)
    {
        lock (_lock)
        {
            _attemptRepository.Delete(attemptId);
            if (_activeMatch is not null)
            {
                _activeAttempts = _attemptRepository.GetByMatchId(_activeMatch.Id).ToList();
            }
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Завершает активный матч (открытая попытка сохраняется как Incomplete).</summary>
    public DuelMatch? FinishMatch(TimeSpan? openAttemptElapsed = null, DateTime? endedAtUtc = null)
    {
        DuelMatch finished;
        lock (_lock)
        {
            if (_activeMatch is null)
            {
                return null;
            }

            if (_isAttemptInProgress && !_currentAttemptSaved)
            {
                var incomplete = new Attempt
                {
                    MatchId = _activeMatch.Id,
                    AttemptNumber = _currentAttemptNumber,
                    StartedAt = _currentAttemptStartedAtUtc,
                    EndedAt = endedAtUtc ?? DateTime.UtcNow,
                    DurationMs = openAttemptElapsed is TimeSpan t ? (long)Math.Max(0, t.TotalMilliseconds) : null,
                    Status = AttemptStatus.Incomplete,
                    Source = "manual",
                };
                _attemptRepository.Add(incomplete);
            }

            var attempts = _attemptRepository.GetByMatchId(_activeMatch.Id);
            bool hasCompleted = attempts.Any(a => a.Status == AttemptStatus.Completed && a.DurationMs.HasValue);

            _activeMatch.EndedAt = endedAtUtc ?? DateTime.UtcNow;
            _activeMatch.Status = hasCompleted ? MatchStatus.Completed : MatchStatus.Incomplete;
            _matchRepository.Update(_activeMatch);

            finished = _activeMatch;
            _activeMatch = null;
            _activeAttempts = new List<Attempt>();
            _isAttemptInProgress = false;
            _currentAttemptSaved = false;
            _currentAttemptNumber = 0;
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
        return finished;
    }
}

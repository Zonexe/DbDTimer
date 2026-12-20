using DbDTimer.Core.Models;
using DbDTimer.Core.Repositories;
using DbDTimer.Core.Services;

namespace DbDTimer.Tests;

public class MatchSessionServiceTests
{
    private sealed class InMemoryMatchRepository : IDuelMatchRepository
    {
        private readonly List<DuelMatch> _matches = new();
        private int _nextId = 1;

        public int Add(DuelMatch match)
        {
            match.Id = _nextId++;
            _matches.Add(match);
            return match.Id;
        }

        public DuelMatch? GetById(int id) => _matches.FirstOrDefault(m => m.Id == id);

        public IReadOnlyList<DuelMatch> GetAll() => _matches.ToList();

        public void Update(DuelMatch match)
        {
            var idx = _matches.FindIndex(m => m.Id == match.Id);
            if (idx >= 0)
            {
                _matches[idx] = match;
            }
        }

        public void Delete(int id) => _matches.RemoveAll(m => m.Id == id);
    }

    private sealed class InMemoryAttemptRepository : IAttemptRepository
    {
        private readonly List<Attempt> _attempts = new();
        private int _nextId = 1;

        public int Add(Attempt attempt)
        {
            attempt.Id = _nextId++;
            _attempts.Add(attempt);
            return attempt.Id;
        }

        public IReadOnlyList<Attempt> GetByMatchId(int matchId) =>
            _attempts.Where(a => a.MatchId == matchId).OrderBy(a => a.AttemptNumber).ToList();

        public IReadOnlyList<Attempt> GetAll() => _attempts.ToList();

        public int GetNextAttemptNumber(int matchId) =>
            _attempts.Where(a => a.MatchId == matchId).Select(a => a.AttemptNumber).DefaultIfEmpty(0).Max() + 1;

        public void Update(Attempt attempt)
        {
            var idx = _attempts.FindIndex(a => a.Id == attempt.Id);
            if (idx >= 0)
            {
                _attempts[idx] = attempt;
            }
        }

        public void Delete(int id) => _attempts.RemoveAll(a => a.Id == id);
    }

    private static MatchSessionService CreateService() =>
        new(new InMemoryMatchRepository(), new InMemoryAttemptRepository());

    [Fact]
    public void StartMatch_CreatesActiveMatch_AndBlocksSecondActiveMatch()
    {
        var session = CreateService();

        var match = session.StartMatch(survivorPlayerId: 1, killerPlayerId: 2, killerId: 5);

        Assert.Equal(MatchStatus.Active, match.Status);
        Assert.NotNull(session.ActiveMatch);
        Assert.Equal(1, session.CurrentAttemptNumber);
        Assert.Throws<InvalidOperationException>(() => session.StartMatch(1, 2, 5));
    }

    [Fact]
    public void BeginAndRecordAttempt_AutoNumbersSequentially()
    {
        var session = CreateService();
        session.StartMatch(1, 2, 3);

        Assert.True(session.BeginAttempt());
        var first = session.RecordCompletedAttempt(TimeSpan.FromSeconds(42), "hud");
        Assert.True(session.BeginAttempt());
        var second = session.RecordCompletedAttempt(TimeSpan.FromSeconds(65), "manual");

        Assert.Equal(1, first!.AttemptNumber);
        Assert.Equal(2, second!.AttemptNumber);
        Assert.Equal("hud", first.Source);
        Assert.Equal("manual", second.Source);
        Assert.Equal(2, session.ActiveMatchAttempts.Count);
        Assert.Equal(3, session.CurrentAttemptNumber);
    }

    [Fact]
    public void RecordCompletedAttempt_PreventsDoubleSave()
    {
        var session = CreateService();
        session.StartMatch(1, 2, 3);
        session.BeginAttempt();

        var firstSave = session.RecordCompletedAttempt(TimeSpan.FromSeconds(30), "hud");
        var duplicateSave = session.RecordCompletedAttempt(TimeSpan.FromSeconds(31), "manual");

        Assert.NotNull(firstSave);
        Assert.Null(duplicateSave);
        Assert.Single(session.ActiveMatchAttempts);
    }

    [Fact]
    public void BeginAttempt_WhileAlreadyInProgress_ReturnsFalse()
    {
        var session = CreateService();
        session.StartMatch(1, 2, 3);

        Assert.True(session.BeginAttempt());
        Assert.False(session.BeginAttempt());
    }

    [Fact]
    public void DiscardOpenAttempt_DoesNotSaveRow()
    {
        var session = CreateService();
        session.StartMatch(1, 2, 3);
        session.BeginAttempt();

        session.DiscardOpenAttempt();

        Assert.False(session.IsAttemptInProgress);
        Assert.Empty(session.ActiveMatchAttempts);
        Assert.Equal(1, session.CurrentAttemptNumber);
    }

    [Fact]
    public void FinishMatch_WithCompletedAttempt_MarksCompleted_AndClosesOpenAsIncomplete()
    {
        var session = CreateService();
        session.StartMatch(1, 2, 3);
        session.BeginAttempt();
        session.RecordCompletedAttempt(TimeSpan.FromSeconds(50), "hud");
        session.BeginAttempt();

        var finished = session.FinishMatch(openAttemptElapsed: TimeSpan.FromSeconds(12));

        Assert.NotNull(finished);
        Assert.Equal(MatchStatus.Completed, finished!.Status);
        Assert.Null(session.ActiveMatch);
    }

    [Fact]
    public void FinishMatch_WithoutCompletedAttempts_MarksIncomplete()
    {
        var session = CreateService();
        session.StartMatch(1, 2, 3);
        session.BeginAttempt();

        var finished = session.FinishMatch(TimeSpan.FromSeconds(8));

        Assert.NotNull(finished);
        Assert.Equal(MatchStatus.Incomplete, finished!.Status);
    }

    [Fact]
    public void UpdateAndDeleteAttempt_UpdatesActiveList()
    {
        var session = CreateService();
        session.StartMatch(1, 2, 3);
        session.BeginAttempt();
        var attempt = session.RecordCompletedAttempt(TimeSpan.FromSeconds(25), "hud")!;

        attempt.Status = AttemptStatus.Cancelled;
        session.UpdateAttempt(attempt);
        Assert.Equal(AttemptStatus.Cancelled, session.ActiveMatchAttempts[0].Status);

        session.DeleteAttempt(attempt.Id);
        Assert.Empty(session.ActiveMatchAttempts);
    }
}

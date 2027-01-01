using System.Runtime.CompilerServices;

namespace DojinshiShop.ZeroDay.Domain.VisibilityUi;

public sealed class LoadedSessions<TGame>
    where TGame : class
{
    private sealed class Session(bool loaded, string? savedAt)
    {
        public readonly bool Loaded = loaded;
        public readonly string? SavedAt = savedAt;
    }

    private readonly ConditionalWeakTable<TGame, Session> _sessions = new();

    public void Record(TGame game, bool loaded, string? savedAt)
    {
        _sessions.Remove(game);
        _sessions.Add(game, new Session(loaded, savedAt));
    }

    public (bool Loaded, string? SavedAt)? Find(TGame game)
    {
        return _sessions.TryGetValue(game, out Session? session)
            ? (session.Loaded, session.SavedAt)
            : null;
    }

    public void Remove(TGame game)
    {
        _sessions.Remove(game);
    }
}

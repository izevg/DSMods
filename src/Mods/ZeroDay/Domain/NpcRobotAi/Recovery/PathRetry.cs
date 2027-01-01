namespace DojinshiShop.ZeroDay.Domain.NpcRobotAi;

public sealed class PathRetry
{
    private const float CooldownSeconds = 1.5f;
    private float _retryAt;

    public bool Pending { get; private set; }

    public bool IsDue(float now) => Pending && now >= _retryAt;

    public void Delay(float now)
    {
        Pending = true;
        _retryAt = now + CooldownSeconds;
    }

    public void Clear() => Pending = false;
}

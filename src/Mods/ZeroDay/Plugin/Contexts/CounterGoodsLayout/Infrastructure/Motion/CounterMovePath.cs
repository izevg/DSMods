using Hshop.Game;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal sealed class CounterMovePath : MonoBehaviour
{
    private Vector3 _waypointPos;
    private Vector3 _finalPos;
    private Quaternion _finalRot;
    private float _secondDuration;
    private float _secondLift;
    private Quaternion _waypointRot;
    private CounterMoveAdapter.MotionIdentity _first;

    internal float SecondDuration => _secondDuration;
    internal CounterMove? FirstMove => _first.Move;

    internal void ResyncFirstMove(CounterMove move) => _first = CounterMoveAdapter.Identify(move);

    internal static CounterMovePath Go(
        GameObject go,
        (Vector3 Position, Quaternion Rotation) waypoint,
        (float Duration, float Delay, float Lift) firstLeg,
        (Vector3 Position, Quaternion Rotation) finalPose,
        (float Duration, float Lift) secondLeg
    )
    {
        CounterMovePath path =
            go.GetComponent<CounterMovePath>() ?? go.AddComponent<CounterMovePath>();
        path._waypointPos = waypoint.Position;
        path._waypointRot = waypoint.Rotation;
        path._finalPos = finalPose.Position;
        path._finalRot = finalPose.Rotation;
        path._secondDuration = secondLeg.Duration;
        path._secondLift = secondLeg.Lift;
        path.enabled = true;
        CounterMove? move = CounterMove.Go(
            go,
            waypoint.Position,
            waypoint.Rotation,
            firstLeg.Duration,
            firstLeg.Delay,
            firstLeg.Lift
        );
        path._first = CounterMoveAdapter.Identify(move);
        if (
            move == null
            || !move.to.Equals(waypoint.Position)
            || !move.r1.Equals(waypoint.Rotation)
        )
        {
            path._first = default;
            path.enabled = false;
        }
        return path;
    }

    internal static void Cancel(GameObject? go)
    {
        if (go != null && go.TryGetComponent(out CounterMovePath path))
        {
            Cancel(path);
        }
    }

    internal static void Cancel(CounterMovePath? path)
    {
        if (path != null)
        {
            path.enabled = false;
        }
    }

    internal static void FinishIfPending(GameObject? go)
    {
        if (go != null && go.TryGetComponent(out CounterMovePath path) && path.enabled)
        {
            path.enabled = false;
            go.transform.SetPositionAndRotation(path._finalPos, path._finalRot);
        }
    }

    internal void LateUpdate()
    {
        if (
            !TryGetComponent<CounterItem>(out var item)
            || !TryGetComponent(out CounterMove move)
            || !_first.Matches(CounterMoveAdapter.Identify(move))
            || (move.to - _waypointPos).sqrMagnitude > 1e-6f
        )
        {
            enabled = false;
            return;
        }

        if (move.enabled)
        {
            return;
        }

        enabled = false;
        var actual = CounterMoveAdapter.ActualPose(transform);
        // Unity can round the final interpolation and normalize the written rotation.
        bool reachedWaypoint =
            (actual.Position - _waypointPos).sqrMagnitude <= 1e-10f
            && ReachedWaypointRotation(actual.Rotation, _waypointRot);
        if (move.t < 1f || !reachedWaypoint || !RegisterGoods.PermitDelayedLaunch(item.register))
        {
            return;
        }

        CounterMove? next = CounterMove.Go(
            gameObject,
            _finalPos,
            _finalRot,
            _secondDuration,
            0f,
            _secondLift
        );
        if (next != null && next.to.Equals(_finalPos) && next.r1.Equals(_finalRot))
        {
            RegisterGoods.TrackPathLeg(item, next, actual);
        }
    }

    private static bool ReachedWaypointRotation(Quaternion actual, Quaternion waypoint)
    {
        float sign = Quaternion.Dot(actual, waypoint) < 0f ? -1f : 1f;
        float x = actual.x - sign * waypoint.x;
        float y = actual.y - sign * waypoint.y;
        float z = actual.z - sign * waypoint.z;
        float w = actual.w - sign * waypoint.w;
        return x * x + y * y + z * z + w * w <= 1e-10f;
    }
}

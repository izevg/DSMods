using System.Diagnostics.CodeAnalysis;
using UnityEngine;

namespace DojinshiShop.ModsBase.Runtime.Resources.Lifetime;

public enum UnityObjectState
{
    ClrNull,
    Destroyed,
    Live,
}

public static class UnityObjectGuard
{
    [SuppressMessage(
        "Maintainability",
        "CA1508",
        Justification = "Unity overloaded equality detects destroyed native objects after a CLR null check."
    )]
    public static UnityObjectState GetState(Object? value) =>
        ReferenceEquals(value, null) ? UnityObjectState.ClrNull
        : value == null ? UnityObjectState.Destroyed
        : UnityObjectState.Live;

    public static bool IsLive(Object? value) => GetState(value) == UnityObjectState.Live;
}

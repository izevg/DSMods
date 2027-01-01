using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using BepInEx.Configuration;
using Hshop;
using Hshop.Game;
using Hshop.UI.ViewModels;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DojinshiShop.ZeroDay.Contexts.CounterGoodsLayout;

internal static class RegisterCounterWidth
{
    private const float WidthScale = 1.22f;
    private const float EquipmentOffset = 0.12f;
    private const string BodyName = "FX_RegisterCounter_Body";

    private static readonly Dictionary<Transform, List<Change>> Units = [];

    internal static ConfigEntry<bool>? Enabled { get; set; }

    internal delegate void CameraPostfix(
        RegisterMode __instance,
        ref float fov,
        bool __runOriginal
    );

    [StructLayout(LayoutKind.Auto)]
    private readonly record struct Change(
        Transform Part,
        Vector3 Original,
        Vector3 Written,
        bool Scale
    )
    {
        private Transform Part { get; } = Part;
        private Vector3 Original { get; } = Original;
        private Vector3 Written { get; } = Written;
        private bool Scale { get; } = Scale;

        internal void Restore()
        {
            if (Part == null)
            {
                return;
            }

            if (Scale && Part.localScale.Equals(Written))
            {
                Part.localScale = Original;
            }
            else if (!Scale && Part.localPosition.Equals(Written))
            {
                Part.localPosition = Original;
            }
        }
    }

    internal static void BeforeApply(Transform unit)
    {
        if (unit != null && Units.TryGetValue(unit, out List<Change> changes))
        {
            Restore(changes);
            Units.Remove(unit);
        }
    }

    internal static void AfterApply(Transform unit, Station mat, bool __runOriginal)
    {
        if (!__runOriginal || Enabled?.Value != true || unit == null || mat == null)
        {
            return;
        }

        Transform body = unit.Find(BodyName);
        if (body == null)
        {
            return;
        }

        var changes = new List<Change>();
        Units.Add(unit, changes);
        Vector3 right = Vector3.Cross(mat.Forward, Vector3.up).normalized;
        Vector3 axis = body.InverseTransformDirection(right);
        Vector3 scale = body.localScale;
        if (Mathf.Abs(axis.x) >= Mathf.Abs(axis.z))
        {
            scale.x *= WidthScale;
        }
        else
        {
            scale.z *= WidthScale;
        }

        changes.Add(new Change(body, body.localScale, scale, Scale: true));
        body.localScale = scale;
        Vector3 shift = unit.InverseTransformVector(-right * EquipmentOffset);
        for (int i = 0; i < unit.childCount; i++)
        {
            Transform part = unit.GetChild(i);
            string name = part.name;
            string? stationId = part.TryGetComponent<Station>(out var station)
                ? station.stationId
                : null;
            bool printer =
                IsPrinterPart(name)
                || string.Equals(stationId, "receipt_printer", StringComparison.Ordinal);
            if (
                printer
                || MovesWithScanner(name)
                || stationId is "pos_screen" or "register_scanner"
            )
            {
                Vector3 position = part.localPosition + (printer ? -shift : shift);
                changes.Add(new Change(part, part.localPosition, position, Scale: false));
                part.localPosition = position;
            }
        }

        Physics.SyncTransforms();
    }

    internal static void AfterCamera(RegisterMode __instance, ref float fov, bool __runOriginal)
    {
        if (
            __runOriginal
            && __instance.Panel is not (RegisterPanel.Change or RegisterPanel.TakeCash)
            && __instance.Reg?.mat != null
            && Units.Count > 0
            && __instance.Reg.mat.transform.parent is { } unit
            && Units.ContainsKey(unit)
        )
        {
            fov += 5f;
        }
    }

    internal static void OnSceneUnloaded(Scene scene)
    {
        foreach (var pair in Units)
        {
            if (pair.Key == null || pair.Key.gameObject.scene == scene)
            {
                Restore(pair.Value);
            }
        }

        PruneUnloadedUnits(scene);
    }

    private static void PruneUnloadedUnits(Scene scene)
    {
        var obsolete = new List<Transform>();
        foreach (Transform unit in Units.Keys)
        {
            if (unit == null || unit.gameObject.scene == scene)
            {
                obsolete.Add(unit!);
            }
        }

        foreach (Transform unit in obsolete)
        {
            Units.Remove(unit);
        }
    }

    internal static void RestoreAll()
    {
        foreach (List<Change> changes in Units.Values)
        {
            Restore(changes);
        }

        Units.Clear();
    }

    private static void Restore(List<Change> changes)
    {
        for (int i = changes.Count - 1; i >= 0; i--)
        {
            changes[i].Restore();
        }
    }

    private static bool MovesWithScanner(string name) =>
        name.Contains("_POS", StringComparison.OrdinalIgnoreCase)
        || name.Contains("_Scanner", StringComparison.OrdinalIgnoreCase)
        || name.Contains("_register_scanner", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("cab_pos", StringComparison.Ordinal)
        || name.StartsWith("cab_scan", StringComparison.Ordinal);

    private static bool IsPrinterPart(string name) =>
        name.Contains("_Printer", StringComparison.OrdinalIgnoreCase)
        || name.Contains("_receipt_printer", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("cab_prn", StringComparison.Ordinal)
        || name.StartsWith("cab_printer", StringComparison.Ordinal);
}

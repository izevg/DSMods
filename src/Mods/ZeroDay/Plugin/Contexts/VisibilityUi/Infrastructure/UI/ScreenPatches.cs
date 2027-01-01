using System;
using System.Diagnostics.CodeAnalysis;
using Hshop;
using Hshop.Game;
using Hshop.UI;
using UnityEngine;

namespace DojinshiShop.ZeroDay.Contexts.VisibilityUi;

internal static class ScreenPatches
{
    internal static class Detach
    {
        internal sealed record Departure(
            ShelfItem Item,
            ShelfSlot Slot,
            Transform Parent,
            Product Product,
            Transform Transform,
            StockBatcher.Batch Batch,
            StockBatcher.Member Member
        );

        internal static void Before(ShelfItem? it, out Departure? __state)
        {
            __state = null;
            if (!VisibilityUiModule.CanPatch || it == null || it.slot == null)
            {
                return;
            }

            Transform transform = it.transform;
            Transform parent = it.slot.transform;
            if (
                !ReferenceEquals(transform.parent, parent)
                || !StockBatcher.batches.TryGetValue(it.slot, out StockBatcher.Batch batch)
            )
            {
                return;
            }

            StockBatcher.Member? member = FindMember(batch, transform);
            if (member is not null)
            {
                __state = new(it, it.slot, parent, member.p, transform, batch, member);
            }
        }

        private static StockBatcher.Member? FindMember(
            StockBatcher.Batch batch,
            Transform transform
        )
        {
            StockBatcher.Member? match = null;
            foreach (StockBatcher.Member member in batch.members)
            {
                if (!ReferenceEquals(member.t, transform))
                {
                    continue;
                }

                if (
                    match is not null
                    || member.p == null
                    || !ReferenceEquals(member.p.transform, transform)
                    || !batch.byProduct.TryGetValue(member.p, out StockBatcher.Member indexed)
                    || !ReferenceEquals(member, indexed)
                )
                {
                    return null;
                }

                match = member;
            }

            return match;
        }

        [SuppressMessage(
            "Design",
            "CA1031",
            Justification = "Detach cleanup records its error without replacing the original exception."
        )]
        internal static Exception? After(Departure? __state, Exception? __exception)
        {
            try
            {
                Reconcile(__state);
            }
            catch (Exception cleanupError)
            {
                if (__exception is null)
                {
                    return cleanupError;
                }

                __exception.Data["StockBatcher.DetachCleanup"] = cleanupError;
            }

            return __exception;
        }

        private static void Reconcile(Departure? departure)
        {
            if (
                departure is not { } old
                || (
                    old.Item != null
                    && ReferenceEquals(old.Item.slot, old.Slot)
                    && old.Transform != null
                    && ReferenceEquals(old.Transform.parent, old.Parent)
                )
            )
            {
                return;
            }

            if (
                !StockBatcher.batches.TryGetValue(old.Slot, out StockBatcher.Batch batch)
                || !ReferenceEquals(batch, old.Batch)
            )
            {
                return;
            }

            StockBatcher.dirty.Add(batch);
            if (
                batch.byProduct.TryGetValue(old.Product, out StockBatcher.Member member)
                && ReferenceEquals(member, old.Member)
                && batch.members.Remove(member)
            )
            {
                batch.byProduct.Remove(old.Product);
                if (
                    old.Product != null
                    && old.Transform != null
                    && old.Transform.parent == null
                    && ReferenceEquals(old.Product.transform, old.Transform)
                    && ReferenceEquals(member.t, old.Transform)
                )
                {
                    ShowOwnedRenderers(member, old.Transform);
                }
            }
        }

        private static void ShowOwnedRenderers(StockBatcher.Member member, Transform product)
        {
            if (!member.hidden)
            {
                return;
            }

            member.hidden = false;
            if (
                member.rs is { } renderers
                && member.was is { } original
                && renderers.Length == original.Length
            )
            {
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer renderer = renderers[i];
                    if (
                        original[i]
                        && renderer != null
                        && !renderer.enabled
                        && renderer.transform.IsChildOf(product)
                    )
                    {
                        renderer.enabled = true;
                    }
                }
            }

            if (
                member.lodWas
                && member.lod != null
                && !member.lod.enabled
                && member.lod.transform.IsChildOf(product)
            )
            {
                member.lod.enabled = true;
            }
        }
    }

    internal static class DialogueOpen
    {
        internal static void Before(DialogueScreen __instance)
        {
            // OnOpen can run again after a cancelled wipe, and can bind a different model.
            if (__instance.m is { } previous)
            {
                previous.AffectionChanged -= __instance.OnAffection;
            }
        }
    }
}

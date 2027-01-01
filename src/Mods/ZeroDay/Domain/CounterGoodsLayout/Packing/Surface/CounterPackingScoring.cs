using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

internal sealed partial class CounterPackingSurface
{
    private void RetainDiverseScoredCandidates()
    {
        int kept = 0;
        int bufferStart = _searchBuffer.Count;
        for (int i = 0; i < _scoredScratch.Count && kept < MaxBacktrackCandidatesPerItem; i++)
        {
            CounterPlacement candidate = _scoredScratch[i].Placement;
            if (IsTooCloseToExisting(bufferStart, candidate, minSeparation: 0.055f))
            {
                continue;
            }

            _searchBuffer.Add(candidate);
            kept++;
        }

        if (kept == 0 && _scoredScratch.Count > 0)
        {
            _searchBuffer.Add(_scoredScratch[0].Placement);
        }
    }

    private bool IsTooCloseToExisting(
        int bufferStart,
        CounterPlacement candidate,
        float minSeparation
    )
    {
        for (int i = bufferStart; i < _searchBuffer.Count; i++)
        {
            CounterPlacement existing = _searchBuffer[i];
            if (
                MathF.Abs(existing.CenterX - candidate.CenterX) < minSeparation
                && MathF.Abs(existing.CenterY - candidate.CenterY) < minSeparation
                && MathF.Abs(existing.YawDeg - candidate.YawDeg) < 10f
            )
            {
                return true;
            }
        }

        return false;
    }

    private (float X, float Y) ResolvePreferredAnchor(CounterItemKind kind)
    {
        (float anchorX, float anchorY) = _preferGoodsSide
            ? _surface.GoodsAnchor
            : _surface.BaggingAnchor;
        if (_preferGoodsSide && kind == CounterItemKind.UprightBox)
        {
            anchorX -= 0.28f;
            anchorY -= 0.18f;
        }

        return (anchorX, anchorY);
    }

    private float ScoreFloorPlacement(CounterPlacement candidate, CounterItemKind kind)
    {
        (float anchorX, float anchorY) = ResolvePreferredAnchor(kind);
        float dx = candidate.CenterX - anchorX;
        float dy = candidate.CenterY - anchorY;
        float score = dx * dx + dy * dy;

        float goodsX = _surface.GoodsAnchor.X;
        float baggingX = _surface.BaggingAnchor.X;
        if (baggingX > goodsX + 0.02f)
        {
            float splitX = (goodsX + baggingX) * 0.5f;
            if (_preferGoodsSide && candidate.Footprint.MaxX > splitX)
            {
                float intrusion = candidate.Footprint.MaxX - splitX;
                score += 0.25f + intrusion * 2.0f;
            }
            else if (!_preferGoodsSide && candidate.CenterX < goodsX)
            {
                float intrusion = goodsX - candidate.CenterX;
                score += 0.25f + intrusion * 2.0f;
            }
        }

        score +=
            kind == CounterItemKind.UprightBox
                ? candidate.CenterY * 0.02f
                : -candidate.CenterY * 0.02f;
        return score;
    }
}

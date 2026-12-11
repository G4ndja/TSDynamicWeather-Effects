using System;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    internal readonly struct BoardSlice
    {
        public readonly Bounds HideVolume;
        public readonly Bounds CutVolume;
        private readonly bool _hasHide;
        private readonly Vector3 _hideMin, _hideMax;
        private readonly bool _hasCut;
        private readonly Vector3 _cutMin, _cutMax;

        public BoardSlice(Bounds hideVolume, Bounds cutVolume)
        {
            HideVolume = hideVolume;
            CutVolume = cutVolume;
            _hasHide = hideVolume.size.y > 0f;
            _hideMin = hideVolume.min;
            _hideMax = hideVolume.max;
            _hasCut = cutVolume.size.y > 0f;
            _cutMin = cutVolume.min;
            _cutMax = cutVolume.max;
        }

        public bool Hides(Vector3 p) =>
            (_hasHide && p.x >= _hideMin.x && p.x <= _hideMax.x && p.y >= _hideMin.y && p.y <= _hideMax.y && p.z >= _hideMin.z && p.z <= _hideMax.z) ||
            (_hasCut && p.x >= _cutMin.x && p.x <= _cutMax.x && p.y >= _cutMin.y && p.y <= _cutMax.y && p.z >= _cutMin.z && p.z <= _cutMax.z);

        public float ExtendEmissionDepth(Vector3 eye, Vector3 forward, float depth, float far)
        {
            if (!_hasHide || forward.y > -0.05f) return depth;
            float floorOfSlice = _hideMin.y;
            float belowSlice = (eye.y - floorOfSlice + 0.65f) / -forward.y;
            if (belowSlice <= depth || belowSlice >= far) return depth;
            Vector3 onSlice = eye + forward * ((eye.y - floorOfSlice) / -forward.y);
            return onSlice.x >= _hideMin.x && onSlice.x <= _hideMax.x && onSlice.z >= _hideMin.z && onSlice.z <= _hideMax.z
                ? belowSlice : depth;
        }
    }

    internal interface IRoofSampler
    {
        float SampleRoof(float x, float z);
    }

    /// <summary>
    /// Zero-allocation 4-way set-associative half-tile roof height cache (2048 sets x 4 ways = 8192 cells).
    /// Prevents hash-collision thrashing when zoomed out over thousands of cells and skips sky particles
    /// that are still above the tallest collider on the board.
    /// </summary>
    internal sealed class PrecipitationMask
    {
        private const float CellSize = 0.5f;
        private const float InvCellSize = 1f / CellSize;
        private const int FillSamplesPerFrame = 24;
        private const int TrickleRefreshPerFrame = 2;
        private const int Ways = 4;
        private const int SetCount = 2048;
        private const int SetMask = SetCount - 1;
        private const float RefreshSeconds = 6.0f;

        private struct Slot
        {
            public int X, Z;
            public float Height;
            public float RefreshAt;
            public bool Valid;
        }

        private readonly IRoofSampler _sampler;
        private readonly Slot[] _slots = new Slot[SetCount * Ways];
        private float _time;
        private float _maxShelterY = float.PositiveInfinity;
        private int _fillBudget;
        private int _refreshBudget;

        public PrecipitationMask(IRoofSampler sampler) => _sampler = sampler;

        public void BeginFrame(float maxShelterY = float.PositiveInfinity) =>
            BeginFrame(Time.unscaledTime, maxShelterY);

        public void BeginFrame(float time, float maxShelterY = float.PositiveInfinity)
        {
            _time = time;
            _maxShelterY = maxShelterY;
            _fillBudget = FillSamplesPerFrame;
            _refreshBudget = TrickleRefreshPerFrame;
        }

        public static int ComputeSetOffset(int cx, int cz) =>
            (((cx * 73856093) ^ (cz * 19349663)) & SetMask) * Ways;

        public bool TrySampleColumn(Vector3 position, out bool sheltered, out float roofHeight)
        {
            // Particles flying in open sky above the board's highest collider cannot be under any roof.
            if (position.y > _maxShelterY)
            {
                roofHeight = float.NegativeInfinity;
                sheltered = false;
                return true;
            }

            int cx = Mathf.FloorToInt(position.x * InvCellSize);
            int cz = Mathf.FloorToInt(position.z * InvCellSize);
            int baseIdx = ComputeSetOffset(cx, cz);

            int hitIdx = -1;
            int replaceIdx = baseIdx;
            float oldestRefresh = float.PositiveInfinity;

            for (int w = 0; w < Ways; w++)
            {
                int idx = baseIdx + w;
                ref Slot candidate = ref _slots[idx];
                if (!candidate.Valid)
                {
                    if (oldestRefresh > float.NegativeInfinity)
                    {
                        replaceIdx = idx;
                        oldestRefresh = float.NegativeInfinity;
                    }
                    continue;
                }
                if (candidate.X == cx && candidate.Z == cz)
                {
                    hitIdx = idx;
                    break;
                }
                if (candidate.RefreshAt < oldestRefresh)
                {
                    oldestRefresh = candidate.RefreshAt;
                    replaceIdx = idx;
                }
            }

            if (hitIdx >= 0)
            {
                ref Slot slot = ref _slots[hitIdx];
                if (slot.RefreshAt <= _time && _refreshBudget > 0)
                {
                    _refreshBudget--;
                    slot.Height = _sampler.SampleRoof((cx + 0.5f) * CellSize, (cz + 0.5f) * CellSize);
                    slot.RefreshAt = _time + RefreshSeconds;
                }
                roofHeight = slot.Height;
                sheltered = position.y <= slot.Height;
                return true;
            }

            if (_fillBudget > 0)
            {
                _fillBudget--;
                float height = _sampler.SampleRoof((cx + 0.5f) * CellSize, (cz + 0.5f) * CellSize);
                _slots[replaceIdx] = new Slot
                {
                    X = cx,
                    Z = cz,
                    Height = height,
                    RefreshAt = _time + RefreshSeconds,
                    Valid = true
                };
                roofHeight = height;
                sheltered = position.y <= height;
                return true;
            }

            roofHeight = float.NegativeInfinity;
            sheltered = false;
            return false;
        }

        public void Clear() => Array.Clear(_slots, 0, _slots.Length);
    }
}

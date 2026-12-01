using System;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    internal readonly struct BoardSlice
    {
        public readonly Bounds HideVolume;
        private readonly bool _hasHide;
        private readonly Vector3 _hideMin, _hideMax;
        private readonly bool _hasCut;
        private readonly Vector3 _cutMin, _cutMax;

        public BoardSlice(Bounds hideVolume, Bounds cutVolume)
        {
            HideVolume = hideVolume;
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

    internal sealed class PrecipitationMask
    {
        private const float CellSize = 0.5f;
        private const float InvCellSize = 1f / CellSize;
        private const int SamplesPerFrame = 96;
        private const int CacheSize = 8192;
        private const int CacheMask = CacheSize - 1;
        private const float RefreshSeconds = 0.45f;

        private struct Slot
        {
            public int X, Z;
            public float Height;
            public float RefreshAt;
            public bool Valid;
        }

        private readonly IRoofSampler _sampler;
        private readonly Slot[] _slots = new Slot[CacheSize];
        private float _time;
        private int _budget;
        private int _refreshBudget;

        public PrecipitationMask(IRoofSampler sampler) => _sampler = sampler;

        public void BeginFrame() => BeginFrame(Time.unscaledTime);

        public void BeginFrame(float time)
        {
            _time = time;
            _budget = SamplesPerFrame;
            _refreshBudget = SamplesPerFrame / 4;
        }

        public bool TrySampleColumn(Vector3 position, out bool sheltered, out float roofHeight)
        {
            int cx = Mathf.FloorToInt(position.x * InvCellSize);
            int cz = Mathf.FloorToInt(position.z * InvCellSize);
            int index = ((cx * 73856093) ^ (cz * 19349663)) & CacheMask;
            ref Slot slot = ref _slots[index];
            bool known = slot.Valid && slot.X == cx && slot.Z == cz;

            if (_budget > 0 && (!known || (slot.RefreshAt <= _time && _refreshBudget > 0)))
            {
                _budget--;
                if (known) _refreshBudget--;
                float height = _sampler.SampleRoof((cx + 0.5f) * CellSize, (cz + 0.5f) * CellSize);
                slot = new Slot
                {
                    X = cx,
                    Z = cz,
                    Height = height,
                    RefreshAt = _time + RefreshSeconds,
                    Valid = true
                };
                known = true;
            }

            roofHeight = known ? slot.Height : float.NegativeInfinity;
            sheltered = known && position.y <= slot.Height;
            return known;
        }

        public void Clear() => Array.Clear(_slots, 0, _slots.Length);
    }
}

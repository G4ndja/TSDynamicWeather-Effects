using System.Collections.Generic;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    internal readonly struct BoardSlice
    {
        public readonly Bounds HideVolume;
        private readonly Bounds _cutVolume;

        public BoardSlice(Bounds hideVolume, Bounds cutVolume)
        {
            HideVolume = hideVolume;
            _cutVolume = cutVolume;
        }

        public bool Hides(Vector3 position) =>
            (HideVolume.size.y > 0f && HideVolume.Contains(position)) ||
            (_cutVolume.size.y > 0f && _cutVolume.Contains(position));

        public float ExtendEmissionDepth(Vector3 eye, Vector3 forward, float depth, float far)
        {
            if (HideVolume.size.y <= 0f || forward.y > -0.05f) return depth;
            float floorOfSlice = HideVolume.min.y;
            float belowSlice = (eye.y - floorOfSlice + 0.65f) / -forward.y;
            if (belowSlice <= depth || belowSlice >= far) return depth;
            Vector3 onSlice = eye + forward * ((eye.y - floorOfSlice) / -forward.y);
            Vector3 min = HideVolume.min;
            Vector3 max = HideVolume.max;
            return onSlice.x >= min.x && onSlice.x <= max.x && onSlice.z >= min.z && onSlice.z <= max.z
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
        private const int SamplesPerFrame = 64;
        private const int MaxCachedCells = 8192;
        private const float RefreshSeconds = 0.45f;
        private readonly IRoofSampler _sampler;
        private readonly Dictionary<Vector2Int, (float Height, float RefreshAt)> _roofs =
            new Dictionary<Vector2Int, (float, float)>(MaxCachedCells);
        private float _time;
        private int _budget;
        private int _refreshBudget;

        public PrecipitationMask(IRoofSampler sampler) => _sampler = sampler;

        public void BeginFrame()
        {
            _time = Time.unscaledTime;
            _budget = SamplesPerFrame;
            _refreshBudget = SamplesPerFrame / 4;
        }

        public bool TryIsSheltered(Vector3 position, out bool sheltered)
        {
            var cell = new Vector2Int(Mathf.FloorToInt(position.x / CellSize), Mathf.FloorToInt(position.z / CellSize));
            bool known = _roofs.TryGetValue(cell, out var roof);
            if (_budget > 0 && (!known || (roof.RefreshAt <= _time && _refreshBudget > 0)))
            {
                _budget--;
                if (known) _refreshBudget--;
                else if (_roofs.Count == MaxCachedCells) _roofs.Clear();
                float height = _sampler.SampleRoof((cell.x + 0.5f) * CellSize, (cell.y + 0.5f) * CellSize);
                roof = (height, _time + RefreshSeconds);
                _roofs[cell] = roof;
                known = true;
            }
            sheltered = known && position.y <= roof.Height;
            return known;
        }

        public void Clear() => _roofs.Clear();
    }
}

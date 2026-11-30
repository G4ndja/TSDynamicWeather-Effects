using Bouncyrock.Physics;
using Unity.Mathematics;
using Unity.Physics;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    internal sealed class TaleSpireShelter : IRoofSampler
    {
        // Include tiles hidden by the board cut, since they still provide cover.
        private readonly CollisionFilter _geometry = BouncePhysicsLayers.GetQueryFilterByLayerNames(
            "Tile", "Props", "TileHidden", "PropsHidden");
        private PhysicsEngine _engine;
        private Aabb _bounds;

        public bool BeginFrame()
        {
            if (!PhysicsEngine.TryGetDefaultEngine(out _engine) || !_engine.PhysicsWorld.IsCreated)
                return false;
            _bounds = _engine.PhysicsWorld.CollisionWorld.CalculateAabb();
            return true;
        }

        public float SampleRoof(float x, float z)
        {
            // The cast covers the whole half-tile cell, including its corners.
            const float radius = 0.36f;
            if (_bounds.Max.y < _bounds.Min.y || x < _bounds.Min.x - radius || x > _bounds.Max.x + radius ||
                z < _bounds.Min.z - radius || z > _bounds.Max.z + radius)
                return float.NegativeInfinity;

            var origin = new float3(x, _bounds.Max.y + 1f, z);
            float distance = origin.y - _bounds.Min.y + 1f;
            return PhysicsEngine.SphereCast(origin, radius, new float3(0f, -1f, 0f),
                out HitInfo hit, distance, false, _geometry, ref _engine.PhysicsWorld)
                ? hit.point.y : float.NegativeInfinity;
        }

        public static BoardSlice ReadSlice()
        {
            var hide = new Bounds(Shader.GetGlobalVector(GlobalShaderData.ID_HideCubeBoundsCenter),
                Shader.GetGlobalVector(GlobalShaderData.ID_HideCubeBoundsSize));
            bool cutting = CameraController.TryGetCutVolume(out CutVolume volume, out Bounds cut) && volume.Active;
            return new BoardSlice(hide, cutting ? cut : default);
        }
    }
}

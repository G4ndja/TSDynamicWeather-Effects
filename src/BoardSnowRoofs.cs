using System;
using System.Collections.Generic;
using Bounce.ManagedCollections;
using Bounce.TaleSpire.AssetManagement;
using DataModel;
using Unity.Collections;
using Unity.Jobs;

namespace TSDynamicWeatherEffects
{
    // Keep the snow map in board coordinates. Changing the view, a cut or a prop's
    // LOD does not invalidate it. Only a board edit or a different set of loaded zones does.
    internal sealed class BoardSnowRoofs : IPresentedAssetChunksVisitor
    {
        private struct Tiles : IPlaceableVisitor
        {
            public SnowRoofMap Map;

            public void Visit(in PlaceableLayout layout, in Placeable placeable, ref ShaderState state)
            {
                // Retain tiles hidden by a cut or hide volume. Skip props and undo history.
                if (layout.Kind != PlaceableKind.Tile || layout.IsDisabled || placeable.DisabledBy.IsSet) return;
                var min = placeable.SelectionBounds.min;
                var max = placeable.SelectionBounds.max;
                Map.AddTile(min.x, min.z, max.x, max.z, min.y);
            }
        }

        private readonly BList<SubBoardSectorId> _sectors = new BList<SubBoardSectorId>();
        private readonly List<Zone> _zones = new List<Zone>();
        private readonly SnowRoofMap _map = new SnowRoofMap();
        private Board _board;
        private ulong _revision;
        private uint _localRevision;
        private float _nextCheck;
        private bool _retry;

        public JobHandle VisitChunk(in Zone.AssetsChunk chunk)
        {
            var tiles = new Tiles { Map = _map };
            chunk.VisitAssets(ref tiles);
            return default;
        }

        public void Update(Board board, float now, WeatherSurface surface)
        {
            if (board?.BoardPresentation == null || now < _nextCheck) return;
            _nextCheck = now + 0.35f;
            try
            {
                Refresh(board, surface);
                _retry = false;
            }
            catch (Exception error)
            {
                // A zone can disappear during a board transition. Keep the last complete
                // GPU map and leave rain, particles and snow rendering operational.
                if (!_retry) UnityEngine.Debug.LogWarning("Weather will retry reading board tiles: " + error);
                _retry = true;
                _nextCheck = now + 2f;
            }
        }

        private void Refresh(Board board, WeatherSurface surface)
        {
            uint localRevision = board.LocalOps.MostRecentlyEnqueuedLocalId;
            bool changed = _retry || board != _board || board.MostRecentGlobalId != _revision ||
                localRevision != _localRevision;
            _sectors.Clear();
            board.AppendAllSectorIds(_sectors);
            int count = 0;
            foreach (var id in _sectors)
            {
                if (!board.TryGetSector(id, out var sector)) continue;
                var zones = sector.Zones;
                for (int i = 0; i < zones.Count; ++i)
                {
                    var zone = zones[i];
                    if (zone == null || !zone.IsPresenting) continue;
                    if (count == _zones.Count) { _zones.Add(zone); changed = true; }
                    else if (_zones[count] != zone) { _zones[count] = zone; changed = true; }
                    count++;
                }
            }
            if (!changed && count == _zones.Count) return;
            if (count < _zones.Count) _zones.RemoveRange(count, _zones.Count - count);
            int minX = 0, minZ = 0, maxX = 0, maxZ = 0;
            for (int i = 0; i < count; i++)
            {
                var origin = _zones[i].Origin;
                int x = (int)origin.x, z = (int)origin.z;
                if (i == 0) { minX = maxX = x; minZ = maxZ = z; }
                minX = Math.Min(minX, x);
                minZ = Math.Min(minZ, z);
                maxX = Math.Max(maxX, x);
                maxZ = Math.Max(maxZ, z);
            }
            // Include tiles extending across a zone boundary in either direction.
            const int pad = Zone.SIDE_LENGTH_I;
            _map.Begin(minX - pad, minZ - pad, maxX + 2 * pad, maxZ + 2 * pad);
            if (count != 0)
            {
                var states = board.BoardPresentation.ShaderStateManager.GetShaderStateArray();
                // VisitChunk is synchronous. The game's visitor API appends a default
                // handle per chunk. No jobs or native references escape this call.
                using var handles = new NativeList<JobHandle>(16, Allocator.Temp);
                foreach (var zone in _zones)
                {
                    handles.Clear();
                    zone.VisitAllPresentedAssetsInBounds(this, states, handles);
                }
            }
            surface.SetSnowRoofs(_map);
            _board = board;
            _revision = board.MostRecentGlobalId;
            _localRevision = localRevision;
        }
    }
}

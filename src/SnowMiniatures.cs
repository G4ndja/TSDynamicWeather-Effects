using System.Collections.Generic;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    // The game's highlight list includes the current morph and the separate base.
    internal sealed class SnowMiniatures : IGmOverlayRendererVisitor
    {
        private readonly List<Renderer> _renderers = new List<Renderer>(64);

        public List<Renderer> Collect()
        {
            _renderers.Clear();
            if (CreaturePresenter.HasInstance)
            {
                foreach (var asset in CreaturePresenter.GetTempReadOnlyViewOfAllCreatureAssets())
                {
                    if (asset != null && asset.IsVisible)
                        asset.VisitActiveHighlightableRenderers(this);
                }
            }
            return _renderers;
        }

        public void Visit(Renderer renderer) => _renderers.Add(renderer);
    }
}

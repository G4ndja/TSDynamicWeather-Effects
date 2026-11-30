using System;
using Bounce.TaleSpire.AssetManagement;
using TaleSpire.ContentManagement;
using Unity.Collections;
using UnityEngine;

namespace TSDynamicWeatherEffects
{
    internal sealed class RainAudio
    {
        private struct Track
        {
            public bool Found;
            public InternedContentAddress Id;
            public ContentAddress.Packed ClipAddress;
        }

        private readonly AudioSource _source;
        private readonly Track[] _tracks = new Track[3];
        private Track _playing;
        private ContentManager.FetchKey _fetch;
        private float _retry;

        public RainAudio(GameObject owner)
        {
            _source = owner.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.loop = true;
            _source.spatialBlend = 0f;
            _source.volume = 0f;
            if (AtmosphereManager.HasInstance)
            {
                var channels = AtmosphereManager.Instance.GetComponents<AudioSource>();
                if (channels.Length > 0) _source.outputAudioMixerGroup = channels[0].outputAudioMixerGroup;
            }
        }

        public void Update(Intensity intensity, bool sheltered)
        {
            if (!AssetDb.HasInstance || !AtmosphereManager.HasInstance) { Stop(); return; }
            if (!_tracks[1].Found && Time.unscaledTime >= _retry)
            {
                _retry = Time.unscaledTime + 4f;
                FindTracks();
            }
            Track requested = _tracks[(int)intensity];
            if (!requested.Found) requested = _tracks[1];
            if (!requested.Found) return;

            var atmosphere = AtmosphereManager.GetCurrentReferenceData();
            if (atmosphere == null) return;
            foreach (var track in _tracks)
            {
                if (track.Found && atmosphere.AmbientMusic.Equals(track.Id))
                {
                    Stop();
                    return;
                }
            }

            if (!_playing.Found || !_playing.Id.Equals(requested.Id))
            {
                Stop();
                _playing = requested;
                var address = requested.ClipAddress;
                _fetch = ContentManager.FetchAudioClip(ref address);
            }
            if (_fetch.IsCreated)
            {
                var state = ContentManager.TryGetAudioClip(_fetch, out _, out _, out var clip, out _);
                if (state == FetchState.Succeeded)
                {
                    _fetch = default;
                    _source.clip = clip;
                    _source.Play();
                }
                else if (state == FetchState.Invalid || state == FetchState.Failed)
                {
                    _fetch = default;
                    Debug.LogWarning("TSDynamicWeatherEffects: the game could not load the rain audio.");
                }
            }

            float volume = intensity == Intensity.Light ? 0.45f : intensity == Intensity.Heavy ? 1f : 0.72f;
            float target = Mathf.Clamp01(atmosphere.AmbientVolume) * volume * (sheltered ? 0.32f : 1f);
            _source.volume = Mathf.MoveTowards(_source.volume, target, Time.unscaledDeltaTime);
        }

        private void FindTracks()
        {
            var music = InternalPackManager.Music;
            if (!music.IsCreated) return;
            using var catalog = music.GetKeyValueArrays(Allocator.Temp);
            for (int i = 0; i < catalog.Keys.Length; i++)
            {
                ref var musicData = ref catalog.Values[i].Value;
                if (musicData.Kind != MusicDataV0.MusicKind.Ambient) continue;
                int tier = GetRainTier(musicData.Name.GetString());
                if (tier < 0) continue;
                _tracks[tier] = new Track
                {
                    Found = true, Id = catalog.Keys[i], ClipAddress = musicData.Address
                };
            }
        }

        internal static int GetRainTier(string name)
        {
            switch (name?.Trim().ToLowerInvariant())
            {
                case "rain, light":
                case "rain, low": return 0;
                case "rain":
                case "rain, medium": return 1;
                case "rain, heavy":
                case "rain, high": return 2;
                default: return -1;
            }
        }

        public void Stop()
        {
            if (!_playing.Found) return;
            if (_fetch.IsCreated) ContentManager.AbandonFetch(ref _fetch);
            _fetch = default;
            _source.Stop();
            _source.clip = null;
            _source.volume = 0f;
            _playing = default;
        }
    }
}

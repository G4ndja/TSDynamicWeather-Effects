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
            public AudioSource Source;
            public ContentManager.FetchKey Fetch;
        }

        private readonly GameObject _owner;
        private readonly Track[] _tracks = new Track[3];
        private float _retry;

        public RainAudio(GameObject owner) => _owner = owner;

        private AudioSource CreateSource()
        {
            var source = _owner.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            source.volume = 0f;
            if (AtmosphereManager.HasInstance)
            {
                var channels = AtmosphereManager.Instance.GetComponents<AudioSource>();
                if (channels.Length > 0) source.outputAudioMixerGroup = channels[0].outputAudioMixerGroup;
            }
            return source;
        }

        public void Update(Vector3 mix, int nextTier, bool sheltered)
        {
            if (!AssetDb.HasInstance || !AtmosphereManager.HasInstance) { Stop(); return; }
            if (!_tracks[1].Found && Time.unscaledTime >= _retry)
            {
                _retry = Time.unscaledTime + 4f;
                FindTracks();
            }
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

            Vector3 volumes = new Vector3(mix.x * 0.45f, mix.y * 0.72f, mix.z);
            for (int i = 0; i < _tracks.Length; i++)
            {
                if (i == 1 || _tracks[i].Found) continue;
                volumes.y += volumes[i];
                volumes[i] = 0f;
                if (nextTier == i) nextTier = 1;
            }
            float volumeScale = Mathf.Clamp01(atmosphere.AmbientVolume) * (sheltered ? 0.32f : 1f);
            for (int i = 0; i < _tracks.Length; i++)
            {
                if (_tracks[i].Found)
                    UpdateTrack(ref _tracks[i], volumes[i] * volumeScale, i == nextTier || volumes[i] > 0f);
            }
        }

        private void UpdateTrack(ref Track track, float volume, bool needed)
        {
            if (!needed)
            {
                StopTrack(ref track);
                return;
            }
            if (track.Source == null) track.Source = CreateSource();
            if (track.Source.clip == null && !track.Fetch.IsCreated)
            {
                var address = track.ClipAddress;
                track.Fetch = ContentManager.FetchAudioClip(ref address);
            }
            if (track.Fetch.IsCreated)
            {
                var state = ContentManager.TryGetAudioClip(track.Fetch, out _, out _, out var clip, out _);
                if (state == FetchState.Succeeded)
                {
                    track.Fetch = default;
                    track.Source.clip = clip;
                    track.Source.Play();
                }
                else if (state == FetchState.Invalid || state == FetchState.Failed)
                {
                    track.Fetch = default;
                    track.Found = false;
                    Debug.LogWarning("TSDynamicWeatherEffects: the game could not load the rain audio.");
                }
            }

            track.Source.volume = Mathf.MoveTowards(track.Source.volume, volume, Time.unscaledDeltaTime);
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
                if (tier < 0 || _tracks[tier].Found) continue;
                _tracks[tier].Found = true;
                _tracks[tier].Id = catalog.Keys[i];
                _tracks[tier].ClipAddress = musicData.Address;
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
            for (int i = 0; i < _tracks.Length; i++) StopTrack(ref _tracks[i]);
        }

        private static void StopTrack(ref Track track)
        {
            if (track.Fetch.IsCreated) ContentManager.AbandonFetch(ref track.Fetch);
            track.Fetch = default;
            if (track.Source == null || track.Source.clip == null) return;
            track.Source.Stop();
            track.Source.clip = null;
            track.Source.volume = 0f;
        }
    }
}

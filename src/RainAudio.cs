using System;
using Bounce.TaleSpire.AssetManagement;
using TaleSpire.ContentManagement;
using Unity.Collections;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal sealed class RainAudio : IDisposable
    {
        private struct Track
        {
            public bool Found;
            public InternedContentAddress Id;
            public ContentAddress.Packed ClipAddress;
            public AudioSource Source;
            public ContentManager.FetchKey Fetch;
            public int Failures;
            public float RetryAt;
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

        public void Update(in WeatherFrame frame, int nextTier, bool sheltered, float userVolume)
        {
            if (userVolume <= 0.001f || !AssetDb.HasInstance || !AtmosphereManager.HasInstance)
            {
                Stop();
                return;
            }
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

            var volumes = new Vector3(frame.RainVolume(Intensity.Light), frame.RainVolume(Intensity.Moderate),
                frame.RainVolume(Intensity.Heavy));
            for (int i = 0; i < _tracks.Length; i++)
            {
                if (i == 1 || (_tracks[i].Found && _tracks[i].Failures < 2)) continue;
                volumes.y += volumes[i];
                volumes[i] = 0f;
                if (nextTier == i) nextTier = 1;
            }
            float baseAmbient = atmosphere.AmbientVolume < 0f ? 0.25f : Mathf.Clamp01(atmosphere.AmbientVolume);
            float volumeScale = Mathf.Clamp01(baseAmbient * Mathf.Clamp(userVolume, 0f, 1.5f)) * (sheltered ? 0.32f : 1f);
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
            if (track.Failures >= 2 || Time.unscaledTime < track.RetryAt) return;
            if (track.Source == null) track.Source = CreateSource();
            if (track.Source.clip == null && !track.Fetch.IsCreated)
            {
                var address = track.ClipAddress;
                track.Fetch = ContentManager.FetchAudioClip(ref address, retryIfFailed: track.Failures > 0);
                if (!track.Fetch.IsCreated)
                {
                    MarkFailure(ref track);
                    return;
                }
            }
            if (track.Fetch.IsCreated && track.Source.clip == null)
            {
                var state = ContentManager.TryGetAudioClip(track.Fetch, out _, out _, out var clip, out _);
                if (state == FetchState.Succeeded)
                {
                    // TaleSpire clears the fetch reference count on delivery and owns the cached clip.
                    track.Fetch = default;
                    track.Source.clip = clip;
                    if (clip != null)
                    {
                        track.Source.Play();
                        track.Failures = 0;
                    }
                    else MarkFailure(ref track);
                }
                else if (state == FetchState.Invalid || state == FetchState.Failed)
                {
                    ContentManager.AbandonFetch(ref track.Fetch);
                    MarkFailure(ref track);
                }
            }

            track.Source.volume = Mathf.MoveTowards(track.Source.volume, volume, Time.unscaledDeltaTime);
        }

        private static void MarkFailure(ref Track track)
        {
            track.Failures++;
            track.RetryAt = Time.unscaledTime + 4f;
            if (track.Failures == 2)
                Debug.LogWarning("TSDynamicWeatherEffects: the game could not load the rain audio after retrying.");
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
                int tier = WeatherPresets.RainTrackTier(musicData.Name.GetString());
                if (tier < 0 || _tracks[tier].Found) continue;
                _tracks[tier].Found = true;
                _tracks[tier].Id = catalog.Keys[i];
                _tracks[tier].ClipAddress = musicData.Address;
            }
        }

        public void AllowRetry()
        {
            for (int i = 0; i < _tracks.Length; i++)
            {
                _tracks[i].Failures = 0;
                _tracks[i].RetryAt = 0f;
            }
        }

        public void Stop()
        {
            for (int i = 0; i < _tracks.Length; i++) StopTrack(ref _tracks[i]);
        }

        private static void StopTrack(ref Track track)
        {
            if (track.Source != null && (track.Source.clip != null || track.Source.volume != 0f))
            {
                if (track.Source.isPlaying) track.Source.Stop();
                track.Source.clip = null;
                track.Source.volume = 0f;
            }
            if (track.Fetch.IsCreated) ContentManager.AbandonFetch(ref track.Fetch);
            track.Fetch = default;
        }

        public void Dispose()
        {
            Stop();
            for (int i = 0; i < _tracks.Length; i++)
            {
                if (_tracks[i].Source != null)
                {
                    Object.Destroy(_tracks[i].Source);
                    _tracks[i].Source = null;
                }
            }
        }
    }
}

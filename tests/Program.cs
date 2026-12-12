using System;
using System.Collections.Generic;
using System.IO;
using TSDynamicWeatherEffects;
using UnityEngine;

namespace Weather.Tests
{
    internal static class Program
    {
        private sealed class FakeRoofSampler : IRoofSampler
        {
            public float Height;
            public int Calls;

            public float SampleRoof(float x, float z)
            {
                Calls++;
                return Height;
            }
        }

        private static void Check(bool condition, string failure)
        {
            if (!condition) throw new InvalidOperationException(failure);
        }

        private static bool Near(float a, float b, float eps = 0.01f) => Math.Abs(a - b) <= eps;

        private static void Main()
        {
            TestTransitions();
            TestSnowCover();
            TestSnowRoofMap();
            TestTrackMatching();
            TestLoginModListFormatter();
            TestPrecipitationMaskAndSlice();
            TestWeatherPacketAndStore();
            TestMultiplayerGmPlayerSync();
            TestConcurrentGmsAndRejoin();
            TestSnowJoin();
            TestScreenDropletsIndoorFade();
            Console.WriteLine("PASS transitions, snow cover, roof map, tracks, login badge, shelter cache, packet codec, GM sync, and droplet fade");
        }

        private static void TestSnowRoofMap()
        {
            var map = new SnowRoofMap();
            map.Begin(-40, -32, 40, 32);
            float Height(float x, float z) =>
                map.Heights[(int)((z - map.MinZ) * map.CellsPerUnit) * map.Width +
                            (int)((x - map.MinX) * map.CellsPerUnit)];

            // A half-tile overhang spans negative coordinates and a zone boundary.
            map.AddTile(-16.5f, -1, -14, 1, 3f);
            map.AddTile(-17, -2, -13, 2, -0.25f);
            map.AddTile(-15, 0, -14, 1, 6f);
            Check(Height(-16.25f, -0.25f) == 3f && Height(-16.75f, 0) == -0.25f &&
                  Height(-14.25f, 0.25f) == 6f && Height(-14, 0) == -0.25f,
                "Tile coverage shifted, or a lower floor replaced the roof above it.");
            map.AddTile(28, 12, 35, 18, 2f);
            Check(Height(32, 15) == 2f && Height(0, 0) == SnowRoofMap.OpenSky,
                "Two distant shelters should be present at once without covering the gap.");
            var buffer = map.Heights;
            map.Begin(-40, -32, 40, 32);
            Check(ReferenceEquals(buffer, map.Heights) && Height(32, 15) == SnowRoofMap.OpenSky,
                "Deleted tile remained in the map or a same-size edit reallocated the buffer.");
            map.Begin(-2048, -256, 4096, 256);
            map.AddTile(-2100, -270, -2000, -240, -2f);
            map.AddTile(4080, 240, 4150, 300, 12f);
            Check(map.Width <= 2048 && map.Height <= 2048 && Height(-2047, -255) == -2f &&
                  Height(4094, 254) == 12f, "Large board exceeded map budget or dropped its edge tiles.");
        }

        private static void TestTransitions()
        {
            var weather = new WeatherTransitions();
            const double time = 1000000;
            weather.Snap(WeatherKind.Rain, Intensity.Heavy);
            var saved = weather.Update(WeatherKind.Rain, Intensity.Heavy, time);
            Check(Near(saved.RainRate, 820f) && Near(saved.RainStrength, 1f) && Near(saved.Puddles, 1f),
                "Saved rain must be fully active on a new board.");
            Check(!weather.IsTransitioning, "Snapped weather must not report IsTransitioning.");

            var start = weather.Update(WeatherKind.Snow, Intensity.Moderate, time);
            Check(weather.IsTransitioning, "Mode switch must report IsTransitioning.");
            var half = weather.Update(WeatherKind.Snow, Intensity.Moderate, time + 10);
            Check(Near(start.RainRate, saved.RainRate) && Near(start.SnowRate, 0f),
                "Changing modes must preserve the current frame.");
            Check(Near(half.RainRate, 410f) && Near(half.SnowRate, 60f) && half.Puddles > 0.9f,
                "Rain/snow and puddle timings diverged.");

            var interrupt = weather.Update(WeatherKind.Rain, Intensity.Light, time + 10);
            Check(Near(interrupt.RainRate, half.RainRate) && Near(interrupt.SnowRate, half.SnowRate) &&
                  Near(interrupt.Puddles, half.Puddles), "Interrupted transition jumped.");
            var light = weather.Update(WeatherKind.Rain, Intensity.Light, time + 30);
            Check(Near(light.RainRate, 190f) && Near(light.SnowRate, 0f) && Near(light.RainStrength, 0.45f),
                "Preset must settle after 20 seconds.");
            var settledPuddles = weather.Update(WeatherKind.Rain, Intensity.Light, time + 70);
            Check(Near(settledPuddles.Puddles, 0.45f) && !weather.IsTransitioning,
                "Puddles must settle after 60 seconds and clear IsTransitioning.");

            weather.Update(WeatherKind.Off, Intensity.Light, time + 71);
            var drying = weather.Update(WeatherKind.Off, Intensity.Light, time + 91);
            Check(Near(drying.RainRate, 0f) && drying.Puddles > 0f && weather.IsTransitioning,
                "Puddles must outlast normal weather.");
            weather.Update(WeatherKind.Off, Intensity.Heavy, time + 100);
            Check(!weather.Update(WeatherKind.Off, Intensity.Heavy, time + 131).HasEffects,
                "Changing an inactive intensity prolonged drying.");

            weather.Snap(WeatherKind.Snow, Intensity.Heavy);
            var snow = weather.Update(WeatherKind.Snow, Intensity.Heavy, time + 150);
            Check(Near(snow.RainRate, 0f) && Near(snow.SnowRate, 230f) && Near(snow.SnowStrength, 1f) && Near(snow.Puddles, 0f),
                "Saved snow must not inherit rain.");
            weather.Snap(WeatherKind.Off, Intensity.Heavy);
            Check(!weather.Update(WeatherKind.Off, Intensity.Heavy, time + 160).HasEffects,
                "Dry board retained a weather effect.");
        }

        private static void TestSnowCover()
        {
            var weather = new WeatherTransitions();
            const double time = 1000000;
            float previous = 0f;
            foreach (var tier in new[] { Intensity.Light, Intensity.Moderate, Intensity.Heavy })
            {
                weather.Snap(WeatherKind.Off, tier);
                var start = weather.Update(WeatherKind.Snow, tier, time);
                var half = weather.Update(WeatherKind.Snow, tier, time + 30);
                Check(start.SnowCover == 0f && half.SnowCover > previous && half.SnowCover < 1f && weather.IsTransitioning,
                    "Snow must build gradually, faster at higher intensities, after the particle fade finishes.");
                previous = half.SnowCover;
                var full = weather.Update(WeatherKind.Snow, tier, time + 180);
                Check(full.SnowCover == 1f && !weather.IsTransitioning && full.Puddles == 0f,
                    "Sustained snowfall should settle at full cover without puddles.");
            }

            weather.Snap(WeatherKind.Off, Intensity.Heavy);
            weather.Update(WeatherKind.Snow, Intensity.Heavy, time);
            for (int i = 1; i <= 1800; i++)
                weather.Update(WeatherKind.Snow, Intensity.Heavy, time + i / 60.0);
            var slower = weather.Update(WeatherKind.Snow, Intensity.Light, time + 30);
            Check(Near(slower.SnowCover, previous) && Near(slower.SnowCover, 0.5f),
                "Frame rate or a tier change altered accumulated snow.");
            var more = weather.Update(WeatherKind.Off, Intensity.Light, time + 40);
            Check(more.SnowCover > slower.SnowCover && more.SnowCover < 0.66f, "Light snow should keep accumulating slowly.");
            var melting = weather.Update(WeatherKind.Off, Intensity.Heavy, time + 65);
            Check(melting.SnowRate == 0f && melting.SnowCover > 0f && melting.SnowCover < more.SnowCover &&
                  melting.HasEffects && weather.IsTransitioning, "Snow cover must outlast falling snow.");
            var resumed = weather.Update(WeatherKind.Snow, Intensity.Heavy, time + 65);
            Check(resumed.SnowCover == melting.SnowCover, "Resuming snowfall caused a jump.");
            Check(weather.Update(WeatherKind.Snow, Intensity.Heavy, time + 125).SnowCover == 1f,
                "Resumed snow should reach full cover.");

            weather.Update(WeatherKind.Off, Intensity.Heavy, time + 125);
            var clear = weather.Update(WeatherKind.Off, Intensity.Heavy, time + 140);
            Check(!weather.Update(WeatherKind.Off, Intensity.Heavy, time + 215).HasEffects && !weather.IsTransitioning,
                "Melted snow should release the weather pass.");
            weather.Snap(WeatherKind.Snow, Intensity.Light);
            var loaded = weather.Update(WeatherKind.Rain, Intensity.Heavy, time + 215);
            Check(loaded.SnowCover == 1f, "Loading or applying snow immediately should cover the board.");
            var rain = weather.Update(WeatherKind.Rain, Intensity.Heavy, time + 230);
            Check(rain.Puddles > 0f && rain.SnowCover > 0f && rain.SnowCover < clear.SnowCover,
                "Rain must wash snow away faster than clear weather.");
            Check(weather.Update(WeatherKind.Rain, Intensity.Heavy, time + 245).SnowCover == 0f,
                "Snow remained after washing away.");
            weather.Snap(WeatherKind.Snow, Intensity.Heavy);
            weather.Snap(WeatherKind.Off, Intensity.Light);
            Check(!weather.Update(WeatherKind.Off, Intensity.Light, time + 245).HasEffects && !weather.IsTransitioning,
                "Board switch or immediate clear retained snow.");
        }

        private static void TestTrackMatching()
        {
            foreach (var (name, tier) in new (string, int)[]
            {
                ("Rain, Medium", 1), ("  RAIN  ", 1), ("Rain, Light", 0), ("Rain, Low", 0),
                ("Rain, HIGH", 2), ("Rain, Heavy", 2), ("Thunder", -1), ("Light rain", -1), (null, -1)
            })
                Check(WeatherPresets.RainTrackTier(name) == tier, $"Unexpected rain track match for {name}.");
        }

        private static void TestLoginModListFormatter()
        {
            string baseText = "TaleSpire Copyright Bouncyrock";
            string first = LoginModListFormatter.Append(baseText, "TSDynamicWeatherEffects", "0.6.0",
                out bool addedHeader, out bool modified);
            Check(addedHeader && modified, "First mod should add Installed Mods header.");
            Check(first.Contains("Installed Mods:") && first.Contains("<indent=5%>TSDynamicWeatherEffects - 0.6.0</indent>"),
                "Formatted badge missing.");

            string duplicate = LoginModListFormatter.Append(first, "TSDynamicWeatherEffects", "0.6.0",
                out _, out bool dupModified);
            Check(!dupModified && duplicate == first, "Duplicate badge should not be appended.");

            string withSecondMod = first + "\n<indent=5%>TSDynamicLights - 0.2.3</indent>";
            string removedShared = LoginModListFormatter.Remove(withSecondMod, "TSDynamicWeatherEffects", "0.6.0", true);
            Check(removedShared.Contains("Installed Mods:") && removedShared.Contains("TSDynamicLights - 0.2.3") &&
                  !removedShared.Contains("TSDynamicWeatherEffects"), "Removing one mod must keep shared header.");

            string cleanedAll = LoginModListFormatter.Remove(first, "TSDynamicWeatherEffects", "0.6.0", addedHeader);
            Check(cleanedAll == baseText, "Removing sole mod must restore original login text.");
        }

        private static void TestPrecipitationMaskAndSlice()
        {
            var sampler = new FakeRoofSampler { Height = 4.5f };
            var mask = new PrecipitationMask(sampler);
            mask.BeginFrame(10f, maxShelterY: 8f);

            // Sky early-out: particles above maxShelterY never query physics or cache
            Check(mask.TrySampleColumn(new Vector3(0.2f, 12f, 0.2f), out bool skySheltered, out _) && !skySheltered,
                "Particle above maxShelterY must be exposed.");
            Check(sampler.Calls == 0, "Sky particle above maxShelterY must not trigger SampleRoof.");

            Check(mask.TrySampleColumn(new Vector3(0.2f, 2f, 0.2f), out bool sheltered, out float roofHeight),
                "First column sample should succeed within budget.");
            Check(sheltered && Near(roofHeight, 4.5f), "Point below roof must be sheltered and report roof height.");
            Check(mask.TrySampleColumn(new Vector3(0.3f, 6f, 0.3f), out bool aboveSheltered, out _) && !aboveSheltered,
                "Point above roof in same cell must be exposed.");
            Check(sampler.Calls == 1, "Same half-tile cell must hit 4-way cache.");

            // Verify 4 colliding cells sharing the exact same set index coexist without thrashing
            mask.Clear();
            sampler.Calls = 0;
            mask.BeginFrame(20f, maxShelterY: 10f);
            int baseSet = PrecipitationMask.ComputeSetOffset(0, 0);
            for (int w = 0; w < 4; w++)
            {
                int cx = w * 2048; // (cx * prime) & 2047 == 0 for multiples of 2048
                Check(PrecipitationMask.ComputeSetOffset(cx, 0) == baseSet, "Expected colliding set index.");
                mask.TrySampleColumn(new Vector3(cx * 0.5f + 0.1f, 2f, 0.1f), out _, out _);
            }
            Check(sampler.Calls == 4, "Four colliding cells should populate all 4 ways.");
            mask.BeginFrame(21f, maxShelterY: 10f);
            for (int w = 0; w < 4; w++)
            {
                int cx = w * 2048;
                mask.TrySampleColumn(new Vector3(cx * 0.5f + 0.1f, 2f, 0.1f), out bool s, out _);
                Check(s, "Colliding cell in 4-way set lost its roof state.");
            }
            Check(sampler.Calls == 4, "4-way associative cache must not thrash on 4 colliding cells.");

            // Refresh after 6.0s expiry
            sampler.Height = 1f;
            mask.BeginFrame(26.5f, maxShelterY: 10f);
            Check(mask.TrySampleColumn(new Vector3(0.1f, 2f, 0.1f), out bool refreshedSheltered, out float refreshedHeight),
                "Expired column should refresh.");
            Check(!refreshedSheltered && Near(refreshedHeight, 1f), "Refreshed roof height not applied.");

            var hide = new Bounds(new Vector3(0f, 5f, 0f), new Vector3(10f, 4f, 10f));
            var cut = new Bounds(new Vector3(20f, 2f, 0f), new Vector3(4f, 4f, 4f));
            var slice = new BoardSlice(hide, cut);
            Check(slice.Hides(new Vector3(0f, 5f, 0f)) && slice.Hides(new Vector3(20f, 2f, 0f)) &&
                  !slice.Hides(new Vector3(0f, 2f, 0f)), "Inline BoardSlice AABB culling mismatch.");
            Check(Near(slice.ExtendEmissionDepth(new Vector3(0f, 10f, 0f), Vector3.down, 4f, 100f), 7.65f),
                "BoardSlice emission depth extension mismatch.");
        }

        private static void TestWeatherPacketAndStore()
        {
            Guid boardA = Guid.NewGuid();
            Guid boardB = Guid.NewGuid();
            var storm = new WeatherState(WeatherKind.Rain, Intensity.Heavy, WindStrength.Gale, true, true, false, true);

            byte[] req = WeatherPacket.EncodeRequest(boardA);
            Check(WeatherPacket.TryReadRequest(req, boardA), "Valid request rejected.");
            Check(!WeatherPacket.TryReadRequest(req, boardB), "Wrong board request accepted.");

            byte[] snap = WeatherPacket.EncodeSnapshot(boardA, 7u, storm, snapImmediate: true);
            Check(snap.Length == 31, "Legacy snapshot size changed.");
            Check(WeatherPacket.TryReadSnapshot(snap, boardA, out uint rev, out WeatherState decoded, out bool immediate),
                "Valid snapshot rejected.");
            Check(rev == 7u && decoded == storm && immediate, "Decoded snapshot fields mismatch.");
            Check(!WeatherPacket.TryReadSnapshot(snap, boardB, out _, out _, out _), "Wrong board snapshot accepted.");

            string tempFile = Path.Combine(Path.GetTempPath(), "tsweather-test-" + Guid.NewGuid().ToString("N") + ".cfg");
            try
            {
                var writerStore = new BoardWeatherStore(tempFile);
                writerStore.Save(boardA, storm);
                var readerStore = new BoardWeatherStore(tempFile);
                Check(readerStore.GetOrDefault(boardA) == storm, "BoardWeatherStore failed to persist boardA weather.");
                Check(readerStore.GetOrDefault(boardB) == WeatherState.Default, "Unknown board must return Default.");
                var winter = storm.WithMode(WeatherKind.Snow);
                int warnings = 0;
                var retry = new BoardWeatherStore(tempFile, _ => ++warnings);
                using (File.Open(tempFile, FileMode.Open, FileAccess.Read, FileShare.None))
                    retry.Save(boardB, winter);
                Check(warnings == 1 && retry.GetOrDefault(boardB) == winter && retry.GetOrDefault(boardA) == storm,
                    "Retry after a failed read lost either a pending edit or an existing board.");
                retry.Save(boardB, winter);
                var restored = new BoardWeatherStore(tempFile);
                Check(restored.GetOrDefault(boardA) == storm && restored.GetOrDefault(boardB) == winter,
                    "Saving after a failed read replaced the other board.");
                // Windows denies replacement while a reader has not granted delete sharing.
                if (OperatingSystem.IsWindows())
                {
                    using (File.Open(tempFile, FileMode.Open, FileAccess.Read, FileShare.Read))
                        retry.Save(boardA, winter);
                    Check(warnings == 2 && new BoardWeatherStore(tempFile).GetOrDefault(boardA) == storm,
                        "A failed write damaged the original file.");
                    retry.Save(boardA, winter);
                    var recovered = new BoardWeatherStore(tempFile);
                    Check(recovered.GetOrDefault(boardA) == winter && recovered.GetOrDefault(boardB) == winter,
                        "Repeating the same settings did not retry a failed write.");
                }
            }
            finally
            {
                if (File.Exists(tempFile)) File.Delete(tempFile);
            }
        }

        private static void TestMultiplayerGmPlayerSync()
        {
            Guid boardA = Guid.NewGuid();
            Guid boardB = Guid.NewGuid();
            const int gmActor = 1;
            const int playerActor = 2;
            const int roguePlayerActor = 3;
            int[] gmList = { gmActor };

            var gmSession = new WeatherSyncSession(null);
            var playerSession = new WeatherSyncSession(null);

            gmSession.SetPhotonRoom(boardA, gmActor, localGm: true, gmList);
            playerSession.SetPhotonRoom(boardA, playerActor, localGm: false, gmList);
            gmSession.ConsumeSnapSignal();
            playerSession.ConsumeSnapSignal();

            // 1. Player cannot edit weather or force immediate apply
            var desiredRain = new WeatherState(WeatherKind.Rain, Intensity.Heavy, WindStrength.Gale);
            Check(!playerSession.CanEdit && !playerSession.TrySetGmState(desiredRain) && !playerSession.TryApplyImmediately(),
                "Player must not be allowed to modify weather.");
            Check(playerSession.ActiveState == WeatherState.Default, "Player state must remain Default.");

            // 2. Spoofed snapshot from a non-GM actor must be ignored
            byte[] forged = WeatherPacket.EncodeSnapshot(boardA, 99u, desiredRain, snapImmediate: true);
            playerSession.Receive(roguePlayerActor, forged);
            Check(playerSession.ActiveState == WeatherState.Default && !playerSession.HasReceivedSync,
                "Player accepted forged snapshot from non-GM actor.");

            // 3. GM sets rain (live transition, snapImmediate = false); flush initial snap first
            gmSession.Tick(1f, (_, __) => true);
            Check(gmSession.TrySetGmState(desiredRain), "GM should be allowed to modify weather.");
            var wire = new List<(int target, byte[] data)>();
            gmSession.Tick(2f, (target, data) => { wire.Add((target, data)); return true; });
            Check(wire.Count == 1 && wire[0].target == 0, "GM should broadcast live weather update to room.");

            playerSession.Receive(gmActor, wire[0].data);
            Check(playerSession.ActiveState == desiredRain && playerSession.HasReceivedSync,
                "Player did not apply GM weather update.");
            Check(!playerSession.ConsumeSnapSignal(), "Live GM edit should transition smoothly without snapping.");

            // 4. Late-joining player requests state and receives targeted immediate snap from GM
            var latePlayer = new WeatherSyncSession(null);
            latePlayer.SetPhotonRoom(boardA, 4, localGm: false, gmList);
            latePlayer.ConsumeSnapSignal();
            wire.Clear();
            latePlayer.Tick(3f, (target, data) => { wire.Add((target, data)); return true; });
            Check(wire.Count == 1 && wire[0].target == gmActor, "Late player must send targeted Request to GM.");

            gmSession.Receive(4, wire[0].data);
            wire.Clear();
            gmSession.Tick(3.1f, (target, data) => { wire.Add((target, data)); return true; });
            Check(wire.Count == 1 && wire[0].target == 4, "GM must send targeted Snapshot reply to late player.");

            latePlayer.Receive(gmActor, wire[0].data);
            Check(latePlayer.ActiveState == desiredRain && latePlayer.ConsumeSnapSignal(),
                "Late-joining player must immediately snap to established GM weather.");

            // 5. Switching to Board B resets player weather cleanly
            latePlayer.SetPhotonRoom(boardB, 4, localGm: false, gmList);
            Check(latePlayer.ActiveState == WeatherState.Default && !latePlayer.HasReceivedSync,
                "Board switch must clear previous board's synced weather.");
        }

        private static void TestConcurrentGmsAndRejoin()
        {
            Guid board = Guid.NewGuid();
            var rain = WeatherState.Default.WithMode(WeatherKind.Rain);
            var snow = WeatherState.Default.WithMode(WeatherKind.Snow);
            int[] gms = { 1, 2 };
            WeatherSyncSession Join(int actor)
            {
                var peer = new WeatherSyncSession(null);
                peer.SetPhotonRoom(board, actor, actor <= 2, gms);
                peer.ConsumeSnapSignal();
                return peer;
            }
            var a = Join(1);
            var b = Join(2);
            var first = Join(3);
            var second = Join(4);
            var wire = new List<(int target, byte[] data)>();
            bool Send(int target, byte[] data) { wire.Add((target, data)); return true; }
            a.Tick(0, Send);
            b.Tick(0, Send);
            a.Receive(2, wire[1].data);
            b.Receive(1, wire[0].data);
            wire.Clear();

            a.TrySetGmState(snow);
            b.TrySetGmState(rain);
            a.Tick(1, Send);
            b.Tick(1, Send);
            a.Receive(2, wire[1].data);
            b.Receive(1, wire[0].data);
            first.Receive(1, wire[0].data);
            first.Receive(2, wire[1].data);
            second.Receive(2, wire[1].data);
            second.Receive(1, wire[0].data);
            Check(a.ActiveState == snow && b.ActiveState == snow && first.ActiveState == snow &&
                second.ActiveState == snow, "Concurrent edits diverged by delivery order.");

            var old = wire[0].data;
            wire.Clear();
            b.TrySetGmState(rain);
            b.Tick(2, Send);
            a.Receive(2, wire[0].data);
            first.Receive(2, wire[0].data);
            first.Receive(1, old);
            Check(a.ActiveState == rain && first.ActiveState == rain, "Stale snapshot replaced a newer author's edit.");
            var request = WeatherPacket.EncodeRequest(board);
            a.Receive(5, request);
            b.Receive(5, request);
            wire.Clear();
            a.Tick(3, Send);
            b.Tick(3, Send);
            Check(wire.Count == 1 && wire[0].target == 5, "Only the current author should answer a late joiner.");
            var late = Join(5);
            late.Receive(2, wire[0].data);
            Check(late.ActiveState == rain, "Late joiner received the losing edit.");

            first.SetPhotonRoom(board, 3, false, Array.Empty<int>());
            Check(!first.HasReceivedSync && first.ActiveState == rain, "Publisher loss should retain weather until resync.");
            first.SetPhotonRoom(board, 3, false, new[] { 2 });
            wire.Clear();
            first.Tick(4, Send);
            Check(wire.Count == 1 && wire[0].target == 2, "Rejoining GM was not queried.");
            first.Receive(2, WeatherPacket.EncodeSnapshot(board, 1, snow, true));
            Check(first.HasReceivedSync && first.ActiveState == snow, "Rejoining GM's reset revision was ignored.");
            first.DetachRoom();
            first.SetPhotonRoom(board, 3, false, new[] { 2 });
            first.Receive(2, WeatherPacket.EncodeSnapshot(board, 1, rain, true));
            Check(first.ActiveState == rain, "Reconnect with the same IDs retained a stale revision.");
            a.SetPhotonRoom(board, 1, true, new[] { 1 });
            wire.Clear();
            a.Tick(5, Send);
            Check(wire.Count == 1 && wire[0].target == 0, "Remaining GM did not take over after publisher left.");
            a.SetPhotonRoom(board, 1, false, Array.Empty<int>());
            Check(!a.CanEdit && a.ActiveState == rain, "Leaving GM mode changed the solo preview.");
        }

        private static void TestSnowJoin()
        {
            var board = Guid.NewGuid();
            int[] gms = { 1 };
            var weather = new WeatherTransitions();
            double now = 100;
            var gm = new WeatherSyncSession(null) { ReadSnowCover = () => weather.SnowCoverAt(now) };
            gm.SetPhotonRoom(board, 1, true, gms);
            gm.ConsumeSnapSignal();
            var wire = new List<byte[]>();
            bool Send(int target, byte[] data) { if (target == 2) wire.Add(data); return true; }
            gm.Tick((float)now, Send);
            foreach (WeatherKind kind in new[] { WeatherKind.Snow, WeatherKind.Off, WeatherKind.Rain })
            {
                weather.Snap(kind == WeatherKind.Snow ? WeatherKind.Off : WeatherKind.Snow, Intensity.Heavy);
                var state = WeatherState.Default.WithTier(Intensity.Heavy).WithMode(kind);
                gm.TrySetGmState(state);
                weather.Update(kind, state.Tier, now);
                now += 10;
                wire.Clear();
                gm.Receive(2, WeatherPacket.EncodeRequest(board));
                gm.Tick((float)now, (target, data) => data.Length != 35 && Send(target, data));
                Check(wire.Count == 0, "A failed layer send was replaced by the v1 fallback.");
                gm.Tick((float)now, Send);
                Check(wire.Count == 2 && wire[0].Length == 35 && wire[1].Length == 31,
                    "Joining during snowfall or melt needs a layer and a v1 fallback.");
                for (int first = 0; first <= 1; ++first)
                {
                    var player = new WeatherSyncSession(null);
                    player.SetPhotonRoom(board, 2, false, gms);
                    player.ConsumeSnapSignal();
                    player.Receive(1, wire[first]);
                    player.Receive(1, wire[1 - first]);
                    Check(player.ConsumeSnap(out float? cover) && cover.HasValue && player.ActiveState == state,
                        "Layer lost during snapshot delivery.");
                    var joined = new WeatherTransitions();
                    joined.SnapWithSnow(kind, state.Tier, 12345, cover);
                    foreach (int dt in new[] { 0, 5, 30, 90 })
                        Check(Near(joined.Update(kind, state.Tier, 12345 + dt).SnowCover, weather.SnowCoverAt(now + dt)),
                            "Late joiner did not continue settling or melting from the GM's layer.");
                    player.Receive(1, wire[0]);
                    Check(!player.ConsumeSnapSignal(), "A duplicate layer restarted melting.");
                }
            }

            wire.Clear();
            gm.TryApplyImmediately();
            gm.Receive(2, WeatherPacket.EncodeRequest(board));
            gm.Tick((float)now, Send);
            Check(wire.Count == 1 && wire[0].Length == 31, "Apply Immediately resent the previous partial layer.");
            foreach (float invalid in new[] { float.NaN, -0.01f, 1.1f })
                Check(!WeatherPacket.TryReadSnapshot(WeatherPacket.EncodeSnapshotWithSnow(board, 2, gm.ActiveState, true, invalid),
                    board, out _, out _, out _), "Invalid snow layer accepted.");
        }

        private static void TestScreenDropletsIndoorFade()
        {
            var droplets = new ScreenDroplets(new System.Random(42), createMesh: false);
            for (int i = 0; i < 120; i++)
                droplets.Update(1f / 60f, spawnRain: 0.85f, aspect: 16f / 9f);

            int outdoorCount = droplets.ActiveCount;
            Check(outdoorCount > 0, "Droplets should accumulate while outdoors in rain.");

            // Entering indoor shelter (spawnRain = 0): droplets must NOT vanish on the first frame.
            bool stillVisible = droplets.Update(1f / 60f, spawnRain: 0f, aspect: 16f / 9f);
            Check(stillVisible && droplets.ActiveCount > 0, "Droplets vanished abruptly upon entering shelter.");

            // Still mid-fade at +1.0s indoors
            for (int i = 0; i < 60; i++)
                stillVisible = droplets.Update(1f / 60f, spawnRain: 0f, aspect: 16f / 9f);
            Check(stillVisible, "Droplets faded out too quickly indoors.");

            // Completely gone after ~3.0s indoors
            for (int i = 0; i < 150; i++)
                stillVisible = droplets.Update(1f / 60f, spawnRain: 0f, aspect: 16f / 9f);
            Check(!stillVisible && droplets.ActiveCount == 0, "Droplets did not finish fading out indoors.");
        }
    }
}

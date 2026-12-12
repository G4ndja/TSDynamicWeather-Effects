using System;
using System.IO;

namespace TSDynamicWeatherEffects
{
    internal static class WeatherPacket
    {
        public const byte EventCode = 180;
        public const int RequestBytes = 27;
        public const int SnapshotBytes = 31;
        public const int MaxBytes = SnapshotBytes + sizeof(float);

        private const uint Magic = 0x57545354; // TSTW
        private const byte Version = 1;
        private const byte KindRequest = 1;
        private const byte KindSnapshot = 2;
        private const byte KindSnowSnapshot = 3;
        private const byte FlagSnapImmediate = 1;

        public static byte[] EncodeRequest(Guid board)
        {
            var output = new MemoryStream(RequestBytes);
            using var writer = new BinaryWriter(output);
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(KindRequest);
            writer.Write((byte)0);
            writer.Write(board.ToByteArray());
            writer.Write(0u);
            return output.ToArray();
        }

        public static byte[] EncodeSnapshot(Guid board, uint revision, WeatherState state, bool snapImmediate) =>
            EncodeSnapshotWithSnow(board, revision, state, snapImmediate, null);

        public static byte[] EncodeSnapshotWithSnow(Guid board, uint revision, WeatherState state, bool snapImmediate,
            float? snowCover)
        {
            var output = new MemoryStream(snowCover.HasValue ? MaxBytes : SnapshotBytes);
            using var writer = new BinaryWriter(output);
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(snowCover.HasValue ? KindSnowSnapshot : KindSnapshot);
            writer.Write(snapImmediate ? FlagSnapImmediate : (byte)0);
            writer.Write(board.ToByteArray());
            writer.Write(revision);
            writer.Write((byte)state.Mode);
            writer.Write((byte)state.Tier);
            writer.Write((byte)state.Wind);
            writer.Write(state.PackFlags());
            if (snowCover.HasValue) writer.Write(snowCover.Value);
            return output.ToArray();
        }

        public static bool TryReadRequest(byte[] data, Guid expectedBoard)
        {
            if (data == null || data.Length != RequestBytes || expectedBoard == Guid.Empty)
                return false;

            using var input = new MemoryStream(data, false);
            using var reader = new BinaryReader(input);
            if (reader.ReadUInt32() != Magic ||
                reader.ReadByte() != Version ||
                reader.ReadByte() != KindRequest ||
                reader.ReadByte() != 0)
                return false;

            var board = new Guid(reader.ReadBytes(16));
            uint revision = reader.ReadUInt32();
            return board == expectedBoard && revision == 0;
        }

        public static bool TryReadSnapshot(byte[] data, Guid expectedBoard, out uint revision,
            out WeatherState state, out bool snapImmediate) =>
            TryReadSnapshotWithSnow(data, expectedBoard, out revision, out state, out snapImmediate, out _);

        public static bool TryReadSnapshotWithSnow(
            byte[] data,
            Guid expectedBoard,
            out uint revision,
            out WeatherState state,
            out bool snapImmediate,
            out float? snowCover)
        {
            revision = 0;
            state = WeatherState.Default;
            snapImmediate = false;
            snowCover = null;
            if (data == null || (data.Length != SnapshotBytes && data.Length != MaxBytes) || expectedBoard == Guid.Empty)
                return false;

            bool extended = data.Length == MaxBytes;
            using var input = new MemoryStream(data, false);
            using var reader = new BinaryReader(input);
            if (reader.ReadUInt32() != Magic ||
                reader.ReadByte() != Version ||
                reader.ReadByte() != (extended ? KindSnowSnapshot : KindSnapshot))
                return false;

            byte flags = reader.ReadByte();
            if ((flags & ~FlagSnapImmediate) != 0)
                return false;

            var board = new Guid(reader.ReadBytes(16));
            if (board != expectedBoard)
                return false;

            revision = reader.ReadUInt32();
            if (revision == 0)
                return false;

            byte rawMode = reader.ReadByte();
            byte rawTier = reader.ReadByte();
            byte rawWind = reader.ReadByte();
            byte effectBits = reader.ReadByte();
            if (rawMode > (byte)WeatherKind.Snow ||
                rawTier > (byte)Intensity.Heavy ||
                rawWind > (byte)WindStrength.Gale ||
                (effectBits & ~0x0F) != 0)
                return false;

            snapImmediate = (flags & FlagSnapImmediate) != 0;
            if (extended)
            {
                float layer = reader.ReadSingle();
                if (!snapImmediate || !(layer >= 0f && layer <= 1f)) return false;
                snowCover = layer;
            }
            state = WeatherState.FromFlags(
                (WeatherKind)rawMode,
                (Intensity)rawTier,
                (WindStrength)rawWind,
                effectBits);
            return true;
        }
    }
}

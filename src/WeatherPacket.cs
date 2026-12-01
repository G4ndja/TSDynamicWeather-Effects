using System;
using System.IO;

namespace TSDynamicWeatherEffects
{
    internal static class WeatherPacket
    {
        public const byte EventCode = 180;
        public const int RequestBytes = 27;
        public const int SnapshotBytes = 31;
        public const int MaxBytes = SnapshotBytes;

        private const uint Magic = 0x57545354; // TSTW
        private const byte Version = 1;
        private const byte KindRequest = 1;
        private const byte KindSnapshot = 2;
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

        public static byte[] EncodeSnapshot(Guid board, uint revision, WeatherState state, bool snapImmediate)
        {
            var output = new MemoryStream(SnapshotBytes);
            using var writer = new BinaryWriter(output);
            writer.Write(Magic);
            writer.Write(Version);
            writer.Write(KindSnapshot);
            writer.Write(snapImmediate ? FlagSnapImmediate : (byte)0);
            writer.Write(board.ToByteArray());
            writer.Write(revision);
            writer.Write((byte)state.Mode);
            writer.Write((byte)state.Tier);
            writer.Write((byte)state.Wind);
            writer.Write(state.PackFlags());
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

        public static bool TryReadSnapshot(
            byte[] data,
            Guid expectedBoard,
            out uint revision,
            out WeatherState state,
            out bool snapImmediate)
        {
            revision = 0;
            state = WeatherState.Default;
            snapImmediate = false;
            if (data == null || data.Length != SnapshotBytes || expectedBoard == Guid.Empty)
                return false;

            using var input = new MemoryStream(data, false);
            using var reader = new BinaryReader(input);
            if (reader.ReadUInt32() != Magic ||
                reader.ReadByte() != Version ||
                reader.ReadByte() != KindSnapshot)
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
            state = WeatherState.FromFlags(
                (WeatherKind)rawMode,
                (Intensity)rawTier,
                (WindStrength)rawWind,
                effectBits);
            return true;
        }
    }
}

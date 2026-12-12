using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace TSDynamicWeatherEffects
{
    /// <summary>
    /// Persists GM-chosen weather per board GUID on the GM's machine using atomic file replacement.
    /// </summary>
    internal sealed class BoardWeatherStore
    {
        private const string Header = "TSDynamicWeatherBoardsV1";
        private readonly string _filePath;
        private readonly Action<string> _warn;
        private readonly Dictionary<Guid, WeatherState> _boards = new Dictionary<Guid, WeatherState>();
        private bool _loaded;
        private bool _dirty;

        public BoardWeatherStore(string filePath, Action<string> warn = null)
        {
            _filePath = filePath;
            _warn = warn;
        }

        public WeatherState GetOrDefault(Guid board)
        {
            if (board == Guid.Empty) return WeatherState.Default;
            EnsureLoaded();
            return _boards.TryGetValue(board, out WeatherState state) ? state : WeatherState.Default;
        }

        public void Save(Guid board, WeatherState state)
        {
            if (board == Guid.Empty) return;
            EnsureLoaded();
            if (!_boards.TryGetValue(board, out WeatherState existing) || existing != state)
            {
                _boards[board] = state;
                _dirty = true;
            }
            // Do not replace a file we could not read. Retry unsaved edits on the next Save,
            // including when the GM applies the same settings again.
            if (_loaded && _dirty) FlushToDisk();
        }

        private void EnsureLoaded()
        {
            if (_loaded) return;
            if (string.IsNullOrEmpty(_filePath)) return;

            try
            {
                string[] lines = File.ReadAllLines(_filePath, Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line == Header || line.StartsWith("#", StringComparison.Ordinal))
                        continue;
                    string[] parts = line.Split('|');
                    if (parts.Length != 5) continue;
                    if (!Guid.TryParse(parts[0], out Guid board) || board == Guid.Empty) continue;
                    if (!int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int mode)) continue;
                    if (!int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int tier)) continue;
                    if (!int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out int wind)) continue;
                    if (!byte.TryParse(parts[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out byte flags)) continue;

                    // Edits made while the file was locked take precedence on retry.
                    if (!_dirty || !_boards.ContainsKey(board))
                        _boards[board] = WeatherState.FromFlags(
                            (WeatherKind)mode, (Intensity)tier, (WindStrength)wind, flags);
                }
                _loaded = true;
            }
            catch (FileNotFoundException) { _loaded = true; }
            catch (DirectoryNotFoundException) { _loaded = true; }
            catch (Exception ex)
            {
                _warn?.Invoke("Could not read saved board weather: " + ex.Message);
            }
        }

        private void FlushToDisk()
        {
            if (string.IsNullOrEmpty(_filePath)) return;
            string tempPath = _filePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                string directory = Path.GetDirectoryName(_filePath);
                if (!string.IsNullOrEmpty(directory))
                    Directory.CreateDirectory(directory);

                var sb = new StringBuilder();
                sb.AppendLine(Header);
                foreach (var kv in _boards)
                {
                    WeatherState s = kv.Value;
                    sb.Append(kv.Key.ToString("D"))
                      .Append('|').Append((int)s.Mode)
                      .Append('|').Append((int)s.Tier)
                      .Append('|').Append((int)s.Wind)
                      .Append('|').Append(s.PackFlags().ToString(CultureInfo.InvariantCulture))
                      .AppendLine();
                }

                File.WriteAllText(tempPath, sb.ToString(), Encoding.UTF8);
                if (File.Exists(_filePath))
                    File.Replace(tempPath, _filePath, null);
                else
                    File.Move(tempPath, _filePath);
                _dirty = false;
            }
            catch (Exception ex)
            {
                try { File.Delete(tempPath); }
                catch (Exception cleanup) { _warn?.Invoke("Could not clean up weather file: " + cleanup.Message); }
                _warn?.Invoke("Could not save board weather: " + ex.Message);
            }
        }
    }
}

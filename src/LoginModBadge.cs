using System;
using BepInEx.Logging;
using TMPro;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TSDynamicWeatherEffects
{
    internal static class LoginModListFormatter
    {
        public const string Header = "Installed Mods:";
        public const string HeaderSuffix = "\n\n" + Header;

        public static string FormatEntry(string modName, string modVersion) =>
            $"\n<indent=5%>{modName.Trim()} - {modVersion.Trim()}</indent>";

        public static string Append(string existing, string modName, string modVersion, out bool addedHeader, out bool modified)
        {
            addedHeader = false;
            modified = false;
            string text = existing ?? string.Empty;
            string cleanName = modName?.Trim() ?? string.Empty;
            if (cleanName.Length == 0) return text;

            string entry = FormatEntry(cleanName, modVersion ?? string.Empty);
            string prefix = $"<indent=5%>{cleanName} - ";
            if (text.IndexOf(prefix, StringComparison.OrdinalIgnoreCase) >= 0)
                return text;

            modified = true;
            addedHeader = text.IndexOf(Header, StringComparison.OrdinalIgnoreCase) < 0;
            return text + (addedHeader ? HeaderSuffix : string.Empty) + entry;
        }

        public static string Remove(string existing, string modName, string modVersion, bool addedHeader)
        {
            if (string.IsNullOrEmpty(existing) || string.IsNullOrWhiteSpace(modName))
                return existing ?? string.Empty;

            string entry = FormatEntry(modName, modVersion ?? string.Empty);
            int start = existing.IndexOf(entry, StringComparison.Ordinal);
            if (start < 0) return existing;

            string result = existing.Remove(start, entry.Length);
            if (addedHeader && result.EndsWith(HeaderSuffix, StringComparison.Ordinal))
                result = result.Substring(0, result.Length - HeaderSuffix.Length);
            return result;
        }
    }

    /// <summary>
    /// Standalone login-screen mod list registration compatible with SetInjectionFlag.
    /// </summary>
    internal sealed class LoginModBadge : IDisposable
    {
        private const string LoginScene = "Login";
        private const string TargetObjectName = "Copyright Text";

        private readonly string _name;
        private readonly string _version;
        private readonly ManualLogSource _log;
        private TMP_Text _target;
        private bool _addedHeader;

        public LoginModBadge(string modName, string modVersion, ManualLogSource log)
        {
            _name = modName;
            _version = modVersion;
            _log = log;
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            Apply(SceneManager.GetActiveScene());
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Apply(scene);

        private void OnSceneUnloaded(Scene scene)
        {
            if (scene.name != LoginScene) return;
            _target = null;
            _addedHeader = false;
        }

        private void Apply(Scene scene)
        {
            if (!scene.IsValid() || scene.name != LoginScene) return;
            try
            {
                foreach (TMP_Text label in Object.FindObjectsOfType<TMP_Text>(true))
                {
                    if (label == null || label.name != TargetObjectName || label.gameObject.scene != scene) continue;
                    string updated = LoginModListFormatter.Append(label.text, _name, _version, out bool addedHeader, out bool modified);
                    if (modified)
                    {
                        _target = label;
                        _addedHeader = addedHeader;
                        label.text = updated;
                    }
                    return;
                }
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Could not register login screen mod badge: {ex.Message}");
            }
        }

        public void Dispose()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            if (_target == null) return;
            try
            {
                string cleaned = LoginModListFormatter.Remove(_target.text, _name, _version, _addedHeader);
                if (!string.Equals(_target.text, cleaned, StringComparison.Ordinal))
                    _target.text = cleaned;
            }
            catch (Exception ex)
            {
                _log?.LogWarning($"Could not remove login screen mod badge: {ex.Message}");
            }
            _target = null;
            _addedHeader = false;
        }
    }
}

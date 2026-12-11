using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace CityDwellers.Shared
{
    // Administrator-controlled tracing, independent of Debug/Release builds and
    // chat verbosity. Read once per client AppDomain; restart after changing it.
    // Preserve instrumentation behind this switch rather than removing it.
    public static class RuntimeDebug
    {
        private static readonly Lazy<bool> Configured = new Lazy<bool>(ReadEnabled);

        public static bool Enabled => Configured.Value;

        private static bool ReadEnabled()
        {
            try
            {
                string directory, error;
                if (!SettingsPaths.TryEnsureDirectory(out directory, out error))
                    return false;

                var root = JObject.Parse(File.ReadAllText(
                    Path.Combine(directory, "citydwellers.json")));
                var value = root.GetValue("Debug", StringComparison.OrdinalIgnoreCase);
                return value != null && value.Type == JTokenType.Boolean &&
                    value.Value<bool>();
            }
            catch
            {
                // Unavailable/invalid debug settings must not enable diagnostics
                // or alter a native game operation. Host validates its own config.
                return false;
            }
        }
    }
}

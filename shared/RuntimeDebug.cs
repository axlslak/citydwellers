using System;
using System.IO;
using Newtonsoft.Json.Linq;

namespace CityDwellers.Shared
{
    // Administrator-controlled tracing, independent of Debug/Release builds and
    // chat verbosity. Read once per client AppDomain; restart after changing it.
    // Preserve instrumentation behind these switches rather than removing it.
    public static class RuntimeDebug
    {
        private sealed class TraceSettings
        {
            public bool Debug;
            public bool NavigationTrace;
        }

        private static readonly Lazy<TraceSettings> Configured =
            new Lazy<TraceSettings>(ReadSettings);

        public static bool Enabled => Configured.Value.Debug;
        public static bool NavigationTrace => Configured.Value.NavigationTrace;

        private static bool ReadFlag(JObject root, string name)
        {
            var value = root.GetValue(name, StringComparison.OrdinalIgnoreCase);
            return value != null && value.Type == JTokenType.Boolean && value.Value<bool>();
        }

        private static TraceSettings ReadSettings()
        {
            try
            {
                string directory, error;
                if (!SettingsPaths.TryEnsureDirectory(out directory, out error))
                    return new TraceSettings();

                var root = JObject.Parse(File.ReadAllText(
                    Path.Combine(directory, "citydwellers.json")));
                return new TraceSettings
                {
                    Debug = ReadFlag(root, "Debug"),
                    NavigationTrace = ReadFlag(root, "NavigationTrace")
                };
            }
            catch
            {
                // Unavailable/invalid debug settings must not enable diagnostics
                // or alter a native game operation. Host validates its own config.
                return new TraceSettings();
            }
        }
    }
}

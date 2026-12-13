using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using AOSharp.Core;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Client = AOLite.Client;
using Inventory = AOSharp.Core.Inventory.Inventory;

namespace AOLiteProbe
{
    internal static class Program
    {
        internal static volatile string Stage = "startup";
        internal static int Result = 1;

        private static int Main(string[] args)
        {
            try
            {
                if (args.Length != 1 && args.Length != 2)
                {
                    Console.WriteLine("Usage: AOLiteProbe.exe \"AO folder\" [Character]");
                    Console.WriteLine("Omit Character for a local file check only.");
                    return 2;
                }

                string root = Path.GetFullPath(args[0]);
                string here = AppDomain.CurrentDomain.BaseDirectory;
                Directory.SetCurrentDirectory(here); // AOLite resolves AOSharp.Core from the initial cwd.
                if (Environment.Is64BitProcess) throw new InvalidOperationException("Build the probe as x86.");
                foreach (string file in new[] { "Gamecode.dll", "Connection.dll", "randy31.dll" })
                    Require(root, file);
                if (!Directory.Exists(Path.Combine(root, "cd_image", "data")))
                    throw new DirectoryNotFoundException("Missing AO cd_image\\data directory.");
                foreach (string file in new[] { "AOLite.exe", "AOSharp.Core.dll", "AOSharp.Common.dll",
                    "AOSharp.Bootstrap.dll", "EasyHook.dll", "EasyHook32.dll", "EasyLoad32.dll",
                    "Ionic.Zlib.dll", "Serilog.dll" })
                    Require(here, file);
                Console.WriteLine("[probe] x86; required files found. No login attempted yet.");
                if (args.Length == 1) return 0;
                return Observe(root, args[1].Trim());
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[probe] {0}: {1}: {2}", Stage, ex.GetType().Name, ex.Message);
                return 1;
            }
        }

        private static void Require(string folder, string file)
        {
            string path = Path.Combine(folder, file);
            if (!File.Exists(path)) throw new FileNotFoundException("Missing " + path);
        }

        private static int Observe(string root, string character)
        {
            if (character.Length == 0 || Console.IsInputRedirected)
                throw new InvalidOperationException("Supply a character and use an interactive console.");
            Console.Write("Account for {0}: ", character);
            string username = (Console.ReadLine() ?? "").Trim();
            Console.Write("Password (hidden): ");
            var password = new StringBuilder();
            while (true)
            {
                ConsoleKeyInfo key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter) break;
                if (key.Key == ConsoleKey.Escape) return 2;
                if (key.Key == ConsoleKey.Backspace && password.Length > 0) password.Length--;
                else if (!char.IsControl(key.KeyChar)) password.Append(key.KeyChar);
            }
            Console.WriteLine();
            if (username.Length == 0 || password.Length == 0) return 2;

            var config = new AOLite.ClientConfig
            {
                Credentials = new AOLite.Credentials(username, password.ToString()),
                CharacterName = character,
                Dimension = AOLite.Dimension.RubiKa,
                AOPath = root,
                UseChat = false,
                AutoReconnect = false,
                // PluginProxy loads an assembly by path and discovers IAOPluginEntry.
                // This EXE contains the only observer; no live plugin profile is used.
                Plugins = new List<string> { typeof(Observer).Assembly.Location }
            };
            password.Clear();
            Stage = "starting AOLite";
            Console.WriteLine("[probe] {0}; one login, no reconnect.", Stage);
            using (var deadline = new Timer(_ =>
            {
                Console.Error.WriteLine("[probe] 90s timeout; last stage: " + Stage);
                Environment.Exit(3);
            }, null, 90000, Timeout.Infinite))
            using (var logger = new LoggerConfiguration().MinimumLevel.Debug()
                .WriteTo.Sink(new ProgressSink()).CreateLogger())
            {
                Client.Start(config, logger); // AOLite owns this thread until Disconnect.
            }
            Console.WriteLine("[probe] loop returned; last stage: " + Stage);
            return Result;
        }

        // Avoid printing raw packets, account rosters or authentication payloads.
        private sealed class ProgressSink : ILogEventSink
        {
            private int _errors;

            public void Emit(LogEvent entry)
            {
                string text = entry.MessageTemplate.Text;
                if (text.StartsWith("Gameserver state transition from ", StringComparison.Ordinal))
                {
                    Console.WriteLine("[probe] " + text);
                    return;
                }
                if (text.StartsWith("Starting N3Engine")) Stage = "starting N3 engine";
                else if (text.StartsWith("Requesting dimension info")) Stage = "dimension lookup";
                else if (text.StartsWith("Connecting to ")) Stage = "connecting";
                else if (text.StartsWith("Failed to login")) Stage = "login rejected";
                else if (text.StartsWith("Failed to connect")) Stage = "connection failed";
                else if (text.StartsWith("Could not locate character")) Stage = "character not found (check case)";
                else if (text.StartsWith("Failed to retrieve dimension")) Stage = "dimension lookup failed";
                else if (entry.Level >= LogEventLevel.Error)
                {
                    if (Interlocked.Increment(ref _errors) <= 3)
                        Console.Error.WriteLine("[probe] AOLite error during " + Stage + " (packet details omitted)");
                    return;
                }
                else return;
                Console.WriteLine("[probe] " + Stage);
            }
        }
    }

    public sealed class Observer : IAOPluginEntry
    {
        private readonly Stopwatch _elapsed = new Stopwatch();
        private readonly Process _process = Process.GetCurrentProcess();
        private TimeSpan _cpu;
        private long _lastSample;
        private int _updates, _samples;
        private bool _partial;

        public void Init(string pluginDir)
        {
            if (!Game.IsAOLite) return;
            Program.Stage = "plugin loaded; waiting for local player updates";
            Console.WriteLine("[probe] " + Program.Stage);
            Game.OnUpdate += Update;
        }

        public void Teardown()
        {
            Game.OnUpdate -= Update;
            _process.Dispose();
        }

        private void Update(object sender, float deltaTime)
        {
            if (Game.IsZoning || !Client.InPlay) return;
            if (!_elapsed.IsRunning) Program.Stage = "waiting for matching player identity";
            var player = DynelManager.LocalPlayer;
            if (player == null || player.Pointer == IntPtr.Zero ||
                player.Identity.Instance != Client.LocalDynelId || Client.LocalDynelId == 0) return;
            if (!_elapsed.IsRunning)
            {
                _cpu = _process.TotalProcessorTime;
                _elapsed.Start();
                Console.WriteLine("[probe] local identity matches the selected character.");
            }

            _updates++;
            long ms = _elapsed.ElapsedMilliseconds;
            if (_samples > 0 && ms - _lastSample < 10000) return;
            Console.WriteLine("[probe] +{0}ms sample {1}/3", ms, ++_samples);
            Read("location", () =>
            {
                if (player.VehiclePointer == IntPtr.Zero) return null;
                var p = player.Position;
                return string.Format(CultureInfo.InvariantCulture,
                    "playfield={0} model={1} xyz=({2:F2}, {3:F2}, {4:F2})",
                    Playfield.Identity.Instance, Playfield.ModelIdentity.Instance, p.X, p.Y, p.Z);
            });
            Read("character", () => "level=" + player.Level + " health=" + player.Health +
                " nano=" + player.Nano);
            Read("buffs", () => player.Buffs?.Length.ToString());
            Read("inventory", () => "entries=" + Inventory.Items.Count +
                " free slots=" + Inventory.NumFreeSlots);
            Read("nearby", () => "dynels=" + DynelManager.AllDynels.Count +
                " characters=" + DynelManager.Characters.Count() + " doors=" +
                DynelManager.AllDynels.Count(d => d.Identity.Type == AOSharp.Common.GameData.IdentityType.Door));
            Read("process", () =>
            {
                _process.Refresh();
                var cpu = _process.TotalProcessorTime;
                string rate = _samples == 1 ? "baseline" : string.Format(CultureInfo.InvariantCulture,
                    "{0:F1} updates/s, CPU={1:F1}% of one logical core",
                    _updates * 1000.0 / (ms - _lastSample),
                    (cpu - _cpu).TotalMilliseconds * 100.0 / (ms - _lastSample));
                _cpu = cpu;
                return "private MiB=" + _process.PrivateMemorySize64 / 1048576 +
                    " working set MiB=" + _process.WorkingSet64 / 1048576 + ", " + rate;
            });
            _lastSample = ms;
            _updates = 0;
            Program.Stage = "sample " + _samples + " complete";
            if (_samples != 3) return;
            Teardown();
            Console.WriteLine("[probe] observations " + (_partial ? "partial" : "complete") + "; disconnecting");
            Program.Stage = "disconnect";
            try
            {
                Client.Disconnect();
                Program.Result = _partial ? 4 : 0;
                Program.Stage = "disconnected";
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("[probe] disconnect failed: " + ex.GetType().Name);
            }
        }

        private void Read(string label, Func<string> get)
        {
            Program.Stage = "reading " + label;
            try
            {
                string value = get();
                if (value == null) _partial = true;
                Console.WriteLine("[probe] {0}: {1}", label, value ?? "unavailable");
            }
            catch (Exception ex)
            {
                _partial = true;
                Console.Error.WriteLine("[probe] {0}: {1}", label, ex.GetType().Name);
            }
        }
    }
}

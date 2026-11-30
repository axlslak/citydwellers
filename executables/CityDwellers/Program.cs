using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.ServiceProcess;
using System.Threading;

using CityDwellers.Shared;

using Newtonsoft.Json;

namespace CityDwellers.Host
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            // A handover inspection must not initialize SQL, create defaults,
            // start components or wait for console input.
            if (HasCommand(args, "check-handover"))
                return HandoverCheck.Run(AppDomain.CurrentDomain.BaseDirectory);

            RuntimeLog.Write("Starting City Dwellers.");
            if (ClientlessGameDataBootstrap.IsRestoreCommand(args))
                return ClientlessGameDataBootstrap.Run(args);

            bool isWindows = Environment.OSVersion.Platform == PlatformID.Win32NT;
            bool consoleMode = args != null && Array.Exists(args, arg =>
                string.Equals(arg, "console", StringComparison.OrdinalIgnoreCase));
            bool audit = args != null && Array.Exists(args, arg =>
                string.Equals(arg, "audit", StringComparison.OrdinalIgnoreCase));
            bool buffAudit = args != null && Array.Exists(args, arg =>
                string.Equals(arg, "buff-audit", StringComparison.OrdinalIgnoreCase));
            bool normalStart = args == null || Array.TrueForAll(args, arg =>
                string.Equals(arg, "console", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "audit", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(arg, "buff-audit", StringComparison.OrdinalIgnoreCase));
            if ((audit || buffAudit || consoleMode) && !normalStart) { PrintUsage(); return 1; }
            CityDwellersCoordinator.StartupAuditRequested = audit;
            CityDwellersCoordinator.StartupBuffAuditRequested = buffAudit;
            if (!isWindows && (HasCommand(args, "service") || HasCommand(args, "install-service") ||
                HasCommand(args, "uninstall-service")))
            {
                Console.Error.WriteLine("Windows service commands are unavailable here. Run: mono CityDwellers.exe console");
                return 1;
            }

            if (HasCommand(args, "install-service"))
                return ServiceCommands.Install();

            if (HasCommand(args, "uninstall-service"))
                return ServiceCommands.Uninstall();

            // Mono may report noninteractive even in a terminal. Only Windows
            // uses that property to select the Windows Service Control Manager.
            if (HasCommand(args, "service") || (isWindows && !consoleMode && !Environment.UserInteractive))
            {
                ServiceBase.Run(new CityDwellersWindowsService());
                return 0;
            }

            if (HasCommand(args, "flipper-probe"))
                return RunManualFlipper(false);

            if (HasCommand(args, "flipper-toggle"))
                return RunManualFlipper(true);

            if (HasCommand(args, "bankers-bagaudit"))
                return RunBankersBagAudit();

            if (!normalStart)
            {
                PrintUsage();
                return 1;
            }

            return RunInteractive();
        }

        private static int RunInteractive()
        {
            using (var stop = new ManualResetEvent(false))
            {
                Console.CancelKeyPress += (sender, eventArgs) =>
                {
                    eventArgs.Cancel = true;
                    RuntimeLog.Write("Stop requested from console: " + eventArgs.SpecialKey + ".");
                    stop.Set();
                };

                var inputThread = new Thread(() =>
                {
                    string input = Console.ReadLine();
                    RuntimeLog.Write(input == null ? "Stop requested: console input reached EOF." :
                        "Stop requested: console ENTER.");
                    stop.Set();
                })
                {
                    IsBackground = true,
                    Name = "CityDwellers.ConsoleStop"
                };
                inputThread.Start();

                int exitCode = CityDwellersCoordinator.Run(stop, true);
                if (CityDwellersCoordinator.OperatorShutdownRequested)
                {
                    RuntimeLog.Write("AO operator shutdown: exiting after the component stop budget; no restart.");
                    // A stuck foreground component must not keep a terminal command alive.
                    Environment.Exit(0);
                }
                return exitCode;
            }
        }

        private static int RunManualFlipper(bool toggle)
        {
            using (var stop = new ManualResetEvent(false))
            {
                HostSettings settings;
                if (!CityDwellersCoordinator.Prepare(stop, out settings))
                    return 1;

                Governor.ConfigureAoLoginAdmission(settings);
                return FlipperLoader.Run(
                    new[] { toggle ? "toggle" : "probe" },
                    null,
                    true);
            }
        }

        private static int RunBankersBagAudit()
        {
            using (var stop = new ManualResetEvent(false))
            {
                HostSettings settings;
                if (!CityDwellersCoordinator.Prepare(stop, out settings))
                    return 1;

                Governor.ConfigureAoLoginAdmission(settings);
                BagAuditRunner.Run();
                return Environment.ExitCode;
            }
        }

        private static bool HasCommand(string[] args, string expected)
        {
            return args != null &&
                   args.Length == 1 &&
                   string.Equals(args[0], expected, StringComparison.OrdinalIgnoreCase);
        }

        private static void PrintUsage()
        {
            Console.WriteLine("City Dwellers unified host");
            Console.WriteLine();
            Console.WriteLine("  CityDwellers.exe");
            Console.WriteLine("  CityDwellers.exe console   (Mono: mono CityDwellers.exe console)");
            Console.WriteLine("  CityDwellers.exe [console] audit   (startup audit; either argument order)");
            Console.WriteLine("  Normal startup uses saved banking state without a bag audit.");
            Console.WriteLine("  CityDwellers.exe [console] buff-audit   (refresh saved buffer catalogues)");
            Console.WriteLine("  Normal startup restores known buff catalogues; new buffers learn once.");
            Console.WriteLine("  CityDwellers.exe install-service");
            Console.WriteLine("  CityDwellers.exe uninstall-service");
            Console.WriteLine("  CityDwellers.exe flipper-probe");
            Console.WriteLine("  CityDwellers.exe flipper-toggle");
            Console.WriteLine("  CityDwellers.exe bankers-bagaudit");
            Console.WriteLine("  CityDwellers.exe check-handover   (read-only files and SQL inspection; no AO logins)");
        }
    }

    internal static class CityDwellersCoordinator
    {
        private static string _dataDirectory;
        private static ManagerDatabase _database;
        private static Mutex _managerInstance;
        internal static bool OperatorShutdownRequested { get; private set; }
        internal static bool StartupAuditRequested { get; set; }
        internal static bool StartupBuffAuditRequested { get; set; }

        public static int Run(ManualResetEvent stop, bool interactive)
        {
            HostSettings settings;
            if (!Prepare(stop, out settings))
                return stop.WaitOne(0) ? 0 : 1;

            var governor = new Governor(
                settings,
                interactive,
                TryAcceptShutdown,
                IsManagerRestartRequested,
                DeleteManagerRestartRequest);

            int exitCode = governor.Run(stop);
            OperatorShutdownRequested = governor.OperatorShutdownRequested;
            return exitCode;
        }

        public static bool Prepare(
            ManualResetEvent stop,
            out HostSettings settings)
        {
            settings = null;
            OperatorShutdownRequested = false;

            SettingsPaths.BindRuntimeDirectoryToProcess(
                AppDomain.CurrentDomain.BaseDirectory);

            string runtimeDirectory;
            string dataDirectory;
            string error;
            if (!SettingsPaths.TryEnsureDirectories(
                    out runtimeDirectory,
                    out dataDirectory,
                    out error))
            {
                Console.Error.WriteLine(error);
                return false;
            }

            try
            {
                settings = LoadOrCreateSettings(runtimeDirectory);
                bool created;
                _managerInstance = new Mutex(true, "Global\\CityDwellers.Manager", out created);
                if (!created) { _managerInstance.Dispose(); _managerInstance = null; throw new InvalidOperationException("City Dwellers is already running on this host."); }
                RuntimeLog.Initialize(dataDirectory);
                ManagerHost.InitializeMemory();
                ManagerMemory.Current.ConfigureStartupAudit(StartupAuditRequested);
                ManagerMemory.Current.ConfigureBufferCatalogueAudit(StartupBuffAuditRequested);
                RuntimeLog.Write(StartupBuffAuditRequested
                    ? "Buffer catalogue refresh requested as each buffer becomes ready; paid buffers remain on demand."
                    : "Buffer catalogues use saved capabilities; only new buffers learn their nanos.");
                RuntimeLog.Write(StartupAuditRequested
                    ? "Banker startup audit requested for this host run."
                    : "Banker startup audit disabled; using persisted banking state.");
                RuntimeLog.Write("Opening Manager SQL connection.");
                _database = new ManagerDatabase(runtimeDirectory, failure =>
                    HostFailure.Stop("Business persistence failed; stopping before further physical operations.", failure));
                RuntimeLog.Write("Manager SQL connection opened; loading working state.");
                _database.Initialize();
                RuntimeLog.Write("Manager working state loaded.");
                AppDomain.CurrentDomain.ProcessExit += (sender, args) => _database.Dispose();
                BuildIdentity.StartHost(runtimeDirectory);
                RuntimeLog.Write("BUILD " + BuildIdentity.Label + " | revision=" + BuildIdentity.Revision);
                foreach (string build in BuildIdentity.DescribeComponents(true))
                    RuntimeLog.Write("BUILD " + build);
                _dataDirectory = dataDirectory;
                // Never replay a terminal command from a previous process.
                ShutdownControl.Clear(dataDirectory);
                ReportRuntimeLayout(runtimeDirectory, dataDirectory);
                DeleteManagerRestartRequest();
            }
            catch (Exception ex)
            {
                _database?.Dispose();
                if (_managerInstance != null) { _managerInstance.ReleaseMutex(); _managerInstance.Dispose(); _managerInstance = null; }
                Console.Error.WriteLine("City Dwellers startup failed: " + ex);
                return false;
            }

            RuntimeLog.Write("Portable runtime: " + runtimeDirectory);
            RuntimeLog.Write("Manager working state loaded. One SQL connection; clients use Manager memory.");

            if (!settings.RequireTrustedTime)
            {
                RuntimeLog.Write(
                    "WARNING: trusted-time startup gate is disabled in citydwellers.json.");
                RepositoryUpdates.Start(RuntimeLog.Write);
                return true;
            }

            var gate = new TimeReadinessGate(settings);
            if (!gate.WaitUntilReady(stop))
                return false;

            RuntimeLog.MarkTimeTrusted();
            RuntimeLog.Write("Network time is trustworthy; AO services may start.");
            RepositoryUpdates.Start(RuntimeLog.Write);
            return true;
        }

        private static HostSettings LoadOrCreateSettings(string runtimeDirectory)
        {
            string path = Path.Combine(runtimeDirectory, "citydwellers.json");
            if (!System.IO.File.Exists(path))
            {
                HostSettings defaults = HostSettings.CreateDefault();
                System.IO.File.WriteAllText(
                    path,
                    JsonConvert.SerializeObject(defaults, Formatting.Indented));
                Console.WriteLine("Created unified host settings: " + path);
                throw new InvalidDataException(
                    "Created the complete citydwellers.json template. " +
                    "Replace its example credentials, then start CityDwellers again.");
            }

            HostSettings settings = JsonConvert.DeserializeObject<HostSettings>(
                System.IO.File.ReadAllText(path));
            string validationError;
            if (!HostSettings.TryValidate(settings, out validationError))
                throw new InvalidDataException(
                    "citydwellers.json is invalid: " + validationError);

            return settings;
        }

        private static void ReportRuntimeLayout(
            string runtimeDirectory,
            string dataDirectory)
        {
            List<string> warnings;
            try
            {
                warnings = SettingsPaths.InspectRuntimeLayout(
                    runtimeDirectory,
                    dataDirectory);
            }
            catch (Exception ex)
            {
                RuntimeLog.Write(
                    "WARNING: runtime inventory inspection could not finish: " +
                    ex.Message);
                return;
            }

            if (warnings.Count == 0)
            {
                RuntimeLog.Write("MySQL runtime is ready; disk data is permitted for the item catalogue, logs and diagnostic dumps.");
                return;
            }

            RuntimeLog.Write(
                "Runtime inventory has " + warnings.Count +
                (warnings.Count == 1 ? " notice." : " notices."));
            foreach (string warning in warnings)
                RuntimeLog.Write("WARNING: " + warning);
        }

        private static int StopComponents(
            List<ComponentRunner> components,
            bool unexpectedExit)
        {
            RuntimeLog.Write("Stopping all City Dwellers components.");
            bool cleanupFailure = false;

            var stopBudget = Stopwatch.StartNew();
            TimeSpan maximumStopTime = TimeSpan.FromSeconds(160);

            foreach (ComponentRunner component in components)
            {
                TimeSpan remaining = maximumStopTime - stopBudget.Elapsed;
                if (remaining < TimeSpan.Zero)
                    remaining = TimeSpan.Zero;

                if (!component.Join(remaining))
                {
                    RuntimeLog.Write(
                        component.Name + " did not stop within the unified 160-second stop budget.");
                    cleanupFailure = true;
                }
                else if (component.ExitCode != 0)
                {
                    RuntimeLog.Write(component.Name + " returned exit code " + component.ExitCode +
                        " while components were stopping.");
                    cleanupFailure = true;
                }
            }

            RuntimeLog.Write(
                unexpectedExit
                    ? "Unified host stopped after an earlier component failure; shutdown results are reported above."
                    : cleanupFailure ? "Unified host stopped with component cleanup errors."
                    : "Unified host stopped cleanly.");
            Console.Out.Flush();
            return unexpectedExit || cleanupFailure ? 1 : 0;
        }

        private static ComponentRunner StartManager(WaitHandle managerStop)
        {
            var manager = new ComponentRunner(
                "Manager",
                () => ManagerHost.Run(new string[0], managerStop, false));
            manager.Start();
            return manager;
        }

        private static bool TryAcceptShutdown()
        {
            if (!ShutdownControl.IsRequested) return false;
            try
            {
                var request = ShutdownControl.Read();
                if (request == null || string.IsNullOrWhiteSpace(request.Id) ||
                    string.IsNullOrWhiteSpace(request.Actor) || string.IsNullOrWhiteSpace(request.Authority))
                    throw new InvalidDataException("Missing shutdown actor, authority or request ID.");
                ShutdownControl.Audit(_dataDirectory, request, "host-accepted");
                RuntimeLog.Write("SHUTDOWN from AO: actor=" + request.Actor +
                    "; authority=" + request.Authority + "; channel=" + request.Channel +
                    "; requestedUtc=" + request.RequestedUtc.ToString("O") +
                    "; request=" + request.Id + "; stopping ALL components without restart.");
                // The durable audit is retained even after the one-shot marker is removed.
                try { ShutdownControl.Clear(_dataDirectory); }
                catch (Exception ex) { RuntimeLog.Write("Shutdown marker cleanup: " + ex.Message); }
                return true;
            }
            catch (Exception ex)
            {
                RuntimeLog.Write("AO shutdown could not be read/audited; host remains running: " + ex.Message);
                return false;
            }
        }

        private static bool IsManagerRestartRequested() => ManagerMemory.Current.ManagerRestartRequested();
        private static void DeleteManagerRestartRequest() => ManagerMemory.Current.ClearManagerRestart();

    }

    internal sealed class ComponentRunner
    {
        private readonly Func<int> _run;
        private readonly Thread _thread;

        public ComponentRunner(string name, Func<int> run)
        {
            Name = name;
            _run = run;
            Completed = new ManualResetEvent(false);
            ExitCode = -1;
            _thread = new Thread(Execute)
            {
                IsBackground = false,
                Name = "CityDwellers." + name
            };
        }

        public string Name { get; }
        public ManualResetEvent Completed { get; }
        public int ExitCode { get; private set; }

        public void Start()
        {
            _thread.Start();
        }

        public bool Join(TimeSpan timeout)
        {
            return !_thread.IsAlive || _thread.Join(timeout);
        }

        private void Execute()
        {
            try
            {
                ExitCode = _run();
            }
            catch (Exception ex)
            {
                ExitCode = 1;
                RuntimeLog.Write(Name + " crashed: " + ex);
            }
            finally
            {
                Completed.Set();
            }
        }
    }
}

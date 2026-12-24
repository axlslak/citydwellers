using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;

namespace ToonDump
{
    internal static class Launcher
    {
        private static int Main(string[] args)
        {
            if (args.Length != 2 && args.Length != 3)
            {
                Console.Error.WriteLine("Usage: ToonDump.exe username [password] character");
                return 2;
            }

            string folder = Path.Combine(Path.GetTempPath(), "ToonDump-" + Guid.NewGuid().ToString("N"));
            try
            {
                string password = args.Length == 3 ? args[1] : ReadPassword();
                string character = args[args.Length - 1];
                if (string.IsNullOrWhiteSpace(args[0]) || string.IsNullOrEmpty(password) ||
                    string.IsNullOrWhiteSpace(character))
                {
                    Console.Error.WriteLine("Username, password and character are required.");
                    return 2;
                }

                Directory.CreateDirectory(folder);
                var assembly = Assembly.GetExecutingAssembly();
                using (var stream = assembly.GetManifestResourceStream(assembly.GetManifestResourceNames()[0]))
                using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
                    archive.ExtractToDirectory(folder);

                return Run(folder, args[0], password, character);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("Cannot run ToonDump: " + ex.GetType().Name);
                return 1;
            }
            finally
            {
                try { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
                catch (Exception) { Console.Error.WriteLine("Could not remove temporary folder: " + folder); }
            }
        }

        private static string ReadPassword()
        {
            if (Console.IsInputRedirected) return Console.ReadLine();
            Console.Error.Write("Password: ");
            var input = new StringBuilder();
            while (true)
            {
                var key = Console.ReadKey(true);
                if (key.Key == ConsoleKey.Enter)
                {
                    Console.Error.WriteLine();
                    return input.ToString();
                }
                if (key.Key == ConsoleKey.Backspace && input.Length > 0) input.Length--;
                else if (!char.IsControl(key.KeyChar)) input.Append(key.KeyChar);
            }
        }

        private static int Run(string directory, string username, string password, string character)
        {
            // Isolate Clientless and bound even a stuck connect or teardown. No account
            // data in the extracted files, the worker command line or its environment.
            var start = new ProcessStartInfo(Path.Combine(directory, "SnapshotWorker.exe"))
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardInput = true
            };
            using (var worker = Process.Start(start))
            {
                ConsoleCancelEventHandler cancel = (sender, e) =>
                {
                    e.Cancel = true;
                    Stop(worker);
                };
                Console.CancelKeyPress += cancel;
                try
                {
                    using (var pipe = worker.StandardInput)
                    {
                        foreach (string field in new[] { username, password, character })
                            pipe.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(field)));
                    }
                    if (worker.WaitForExit(90000)) return worker.ExitCode;
                    Console.Error.WriteLine("Clientless did not exit within 90 seconds. Stopping this login.");
                    return 3;
                }
                finally
                {
                    Console.CancelKeyPress -= cancel;
                    Stop(worker);
                }
            }
        }

        private static void Stop(Process worker)
        {
            try
            {
                if (!worker.HasExited) worker.Kill();
                worker.WaitForExit(5000);
            }
            catch (InvalidOperationException) { } // Exited between HasExited and Kill.
        }
    }
}

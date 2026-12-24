using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AOSharp.Clientless;
using AOSharp.Clientless.Common;
using Serilog;
using SmokeLounge.AOtomation.Messaging.Messages.N3Messages;

namespace ToonDump
{
    internal static class Program
    {
        private static int Main(string[] args)
        {
            // Build-time only. The public launcher never forwards command-line options.
            if (ClientlessGameDataBootstrap.IsRestoreCommand(args))
                return ClientlessGameDataBootstrap.Run(args);

            try
            {
                CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
                Console.OutputEncoding = new UTF8Encoding(false);
                string user = ReadField(), password = ReadField(), name = ReadField();
                string report = Capture(user, password, name);
                Console.Write(report);
                return 0;
            }
            catch (TaskCanceledException) { return 1; } // The callback already explained why.
            catch (TimeoutException)
            {
                Console.Error.WriteLine("Timed out waiting for the character and its login data.");
                return 3;
            }
            catch (Exception ex)
            {
                // SDK exceptions can carry account or protocol data.
                Console.Error.WriteLine("Snapshot failed: " + ex.GetType().Name);
                return 1;
            }
        }

        private static string ReadField()
        {
            return Encoding.UTF8.GetString(Convert.FromBase64String(Console.ReadLine()));
        }

        private static string Capture(string user, string password, string name)
        {
            var result = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            FullCharacterMessage full = null;
            int? selected = null;
            Client.Config.AutoReconnect = false;
            Client.CharacterSelect += menu =>
            {
                var character = menu.Characters.FirstOrDefault(c =>
                    string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
                if (character == null)
                {
                    Console.Error.WriteLine("Character not found on this account on Rubi-Ka.");
                    result.TrySetCanceled();
                    return;
                }
                selected = character.Id;
                character.Select();
            };
            Client.Disconnected += () =>
            {
                if (result.TrySetCanceled())
                    Console.Error.WriteLine("Disconnected before receiving the character snapshot.");
            };
            Client.MessageReceived += (sender, message) =>
            {
                if (message.Body is FullCharacterMessage login) full = login;
            };
            // MessageReceived runs BEFORE the SDK applies the packet. OnUpdate runs
            // after it, and SpellList is assigned when both login packets have arrived.
            Client.OnUpdate += (sender, delta) =>
            {
                var player = DynelManager.LocalPlayer;
                if (result.Task.IsCompleted || full == null || player?.SpellList == null ||
                    Inventory.Items == null || selected != player.Identity.Instance) return;
                try { result.TrySetResult(Snapshot.Render(player, full)); }
                catch (Exception ex) { result.TrySetException(ex); }
            };

            try
            {
                Client.UseCurrentDomain(user, password, name, Dimension.RubiKa,
                    new LoggerConfiguration().CreateLogger(), useBuiltInLooper: true, useChat: false);
                if (Task.WhenAny(result.Task, Task.Delay(60000)).GetAwaiter().GetResult() != result.Task)
                    throw new TimeoutException();
                return result.Task.GetAwaiter().GetResult();
            }
            finally
            {
                // Disconnect off the SDK update thread, including on failure.
                try { Client.Disconnect(); }
                catch (InvalidOperationException) when (!Client.InPlay) { }
            }
        }
    }
}

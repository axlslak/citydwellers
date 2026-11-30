using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CityBankers.Shared;
using CityDwellers.Shared;
using MySqlConnector;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CityDwellers.Host
{
    // Inspection only. Never call Coordinator.Prepare or ManagerDatabase.Initialize
    // here: both are allowed to create new state during ordinary startup.
    internal sealed class HandoverCheck
    {
        private readonly string _root;
        private int _errors, _warnings;

        private HandoverCheck(string root) { _root = Path.GetFullPath(root); }

        internal static int Run(string root) => new HandoverCheck(root).Inspect();

        private int Inspect()
        {
            Console.WriteLine("City Dwellers handover inspection: " + _root);
            Console.WriteLine("Reads local files and SQL. No AO logins, defaults, schema upgrades or business writes.");
            CityDwellers.Shared.SettingsPaths.BindRuntimeDirectoryToProcess(_root);

            HostSettings settings = null;
            Check("citydwellers.json", () =>
            {
                var parsed = ReadJson<HostSettings>("citydwellers.json");
                string error;
                if (!HostSettings.TryValidate(parsed, out error))
                {
                    Fail("citydwellers.json: " + error + ".");
                    return;
                }
                settings = parsed;
                Pass("citydwellers.json passes host settings validation; credentials have not been printed or tested against AO.");
            });

            CheckAuthorityList("adminlist.json", "Administrators", true,
                "Startup would recreate the administrator list with Kavem and Doczy. Copy the current list.");
            CheckAuthorityList("banlist.json", "BannedCharacters", false,
                "Startup would create an empty ban list. Copy the current list to retain bans.");
            CheckConfiguration<BankTerminalState>("citybankers-bank-terminal.json", "the built-in bank terminal");
            CheckConfiguration<PhatzPolicyState>("citybankers-phatz-policy.json", "an empty phatz policy");
            CheckConfiguration<List<ItemTemplatePair>>("items-pairs.json", "no saved item-template pairs");

            foreach (string name in new[] { "CityDwellers.exe.config", "CityDwellers.ManagerMemory.dll",
                "CityManager.dll", "CityFlipper.dll", "CityBuddies.dll", "CityBankers.dll", "CityBuffers.dll",
                "AOSharp.Clientless.dll", "MySqlConnector.dll", "Newtonsoft.Json.dll",
                "cai-nav.dll", "cai-nav-rcn.dll", "NavMeshes/6010.Navmesh", "NavMeshes/152.Navmesh" })
                Check(name, () => CheckFile(name));
            Check("GameData", () => ClientlessGameDataBootstrap.CheckOutput(
                Path.Combine(_root, "GameData"), Pass, Fail));

            if (!File.Exists(Path.Combine(_root, "data", "items.json")))
                Warn("Missing data/items.json. Item search and catalogue-dependent banking rules will lack template facts. Copy the catalogue; its binary index is rebuildable.");
            else Check("data/items.json", () => CheckFile("data/items.json"));

            if (settings != null)
            {
                Check("Buffers configuration and assets", () =>
                {
                    var buffers = BufferSettings.Read();
                    if (!buffers.Enabled) return;
                    foreach (string name in new[] { "Settings.json", "BuffsDb.json", "NanoMetadata.json" })
                        CheckFile("Buffers/JSON/" + name);
                    foreach (string name in new[] { "AlreadyInQueue", "BuffMenu", "BuffmacroReply", "CommandNotFound",
                        "FailedToTeamInvite", "FeedbackReply", "InvalidParams", "PermissionError", "RequestRejected",
                        "RetrievingBuffs", "TeamBotsBusy", "TeamBuffTimeout", "TeamInvite" })
                        CheckFile("Buffers/Templates/" + name + "Template.txt");
                });
                if (settings.BankersEnabled)
                    Warn("Banker trust and recovery alerts still name Kavem directly in code; the manager administrator list does not replace that dependency.");
                Check("SQL", () =>
                {
                    using (var database = new ManagerDatabase(_root, failure => { }))
                        database.CheckForHandover(Pass, Warn, Fail);
                });
            }

            Console.WriteLine("Handover inspection: " + _errors + " error(s), " + _warnings + " notice(s).");
            Console.WriteLine("This does not prove backup completeness, SQL write permissions, AO credentials or live bot behaviour.");
            return _errors != 0 ? 1 : _warnings != 0 ? 2 : 0;
        }

        private void CheckAuthorityList(string name, string property, bool requireEntry, string missing)
        {
            if (!File.Exists(Path.Combine(_root, name))) { Warn("Missing " + name + ". " + missing); return; }
            Check(name, () =>
            {
                var state = ReadJson<JObject>(name);
                var names = state[property] as JArray;
                if ((int?)state["Version"] != 1 || names == null || (requireEntry && names.Count == 0) ||
                    names.Any(token => token.Type != JTokenType.String || string.IsNullOrWhiteSpace((string)token) ||
                        ((string)token).Trim().Length > 30 || !((string)token).Trim().All(CharacterNames.IsCharacter)))
                    throw new InvalidDataException();
                Pass(name + " is valid (" + names.Count + " entries); retain it with the handover.");
            });
        }

        private void CheckConfiguration<T>(string name, string fallback) where T : class
        {
            string relative = "config/" + name;
            if (!File.Exists(Path.Combine(_root, relative)))
            {
                Warn("Missing " + relative + ". Startup would use " + fallback + "; confirm this is intentional or copy the current file.");
                return;
            }
            Check(relative, () =>
            {
                ReadJson<T>(relative);
                Pass(relative + " is readable; retain it with the handover.");
            });
        }

        private T ReadJson<T>(string relative) where T : class
        {
            var value = JsonConvert.DeserializeObject<T>(File.ReadAllText(Path.Combine(_root, relative)));
            if (value == null) throw new InvalidDataException();
            return value;
        }

        private void CheckFile(string relative)
        {
            using (var stream = File.OpenRead(Path.Combine(_root, relative)))
                if (stream.Length == 0) throw new InvalidDataException();
            Pass(relative + " is present and readable.");
        }

        private void Check(string label, Action inspect)
        {
            try { inspect(); }
            catch (MySqlException ex)
            {
                // Connector and JSON exception messages can contain configuration
                // values. Keep reports safe to share without exposing credentials.
                Fail(label + " failed (MySQL error " + ex.Number + "). Check MySql settings, server access, database restore and SELECT permissions.");
            }
            catch (Exception ex) { Fail(label + " failed (" + ex.GetType().Name + "). Check that file's contents, dependencies and read permissions."); }
        }

        private void Pass(string message) => Console.WriteLine("OK: " + message);
        private void Warn(string message) { _warnings++; Console.WriteLine("NOTICE: " + message); }
        private void Fail(string message) { _errors++; Console.WriteLine("ERROR: " + message); }
    }
}
